# YRK PDF Web Lite: ผลศึกษาและร่างแผน

ศึกษาเมื่อ 2026-11-11 · เอกสารนี้เป็นผลศึกษาและร่างแผน ยังไม่ได้เขียนโค้ด ไม่แตะ `plan.md` และ `src/`

## อัปเดต 2026-12-03: แนวทางที่คุยกับ Ken (ใช้แทนข้อ 5.1 เมื่อเริ่มทำจริง)

- **เป้าหมายเปลี่ยน:** จากรุ่น Lite 5 อย่าง เป็นเว็บเครื่องมือ PDF ฟรีที่ครบ ราว 20 เครื่องมือ ไม่ลอกใคร ทำของเราให้ดี ครบ และเด่นกว่า จุดเด่นคือไฟล์ไม่ถูกอัปโหลด และมีเครื่องมือที่ทำมาเพื่องานไทย (ข้อความไทย ตรายาง จำนวนเงินเป็นคำ)
- **ลำดับเวลาเดิม:** ทำหลังลง Store (2.0.0)
- **ที่มาของรายการ:** `docs/audit/function-inventory.md` บน main (รหัส F-xxx ด้านล่าง)

| กลุ่ม | เครื่องมือ (รหัสในรายการฟังก์ชัน) |
|---|---|
| **1. ง่าย ทำก่อน** | รวม (PAGE-006), แยกตามช่วง/ทุก N หน้า (PAGE-007), หมุน/ลบ/ย้าย/แทรก/ดึงหน้า (PAGE-001–005), รูปเป็น PDF (PAGE-009), PDF เป็น PNG/JPEG (CONV-004), ใส่รูปและสัญลักษณ์ (EDIT-009–011), ลายเซ็นแบบรูป วาด/พิมพ์/นำเข้า (SIGN-001–003), จำนวนเงินเป็นคำ (FORM-005), หลายหน้าต่อแผ่นและทำเล่มเป็น PDF (PRINT-003, 004) |
| **2. ต้องมีชุดภาษาไทยก่อน** | ข้อความไทย (EDIT-006), ลายน้ำ/หัวท้าย/เลขหน้า (PAGE-014, 015), ตรายางและรับรองสำเนา (SIGN-006–009), ไฮไลต์/โน้ต/รูปทรง (EDIT-001–005), กรอกและสร้างฟอร์ม (FORM-001, 003, 004), ใส่/ปลดรหัส (SEC-001, 002, 004), OCR ไทย (CONV-009), บีบอัด (CONV-006), เปรียบเทียบสองไฟล์ (CAD-009), ส่งออกข้อความ (CONV-005), ทำความสะอาด PDF สแกน (PAGE-016), ทำหลายไฟล์แล้วได้ zip (BATCH-002–007) |
| **3. ยาก ไม่ทำรอบแรก** | PDF เป็น Word/Excel/PowerPoint (CONV-001–003), PDF/A (CONV-007) |
| **4. เก็บไว้ในโปรแกรมเต็ม** | แก้ข้อความเดิมและรูปที่บันทึกแล้ว (EDIT-007, 008, 012, 013), ลายเซ็นดิจิทัล/Digital ID/LTV/ตรวจลายเซ็น (SIGN-010–022), ปิดทับถาวร (SEC-006, 007), e-Tax (ETAX-*), สแกนจากเครื่องสแกน (SCAN-*), DWG/วัดระยะ/นับ (CAD-001–008) |

ส่วนที่เป็นระบบของโปรแกรม (แท็บ ไฟล์ล่าสุด กู้คืน ที่คั่น สำรองข้อมูล อัปเดต) ไม่ยกไปเว็บ

**ชุดภาษาไทยสำหรับเว็บ (งานฐานก่อนกลุ่ม 2):** โปรแกรม Windows ไม่มีปัญหาภาษาไทย ไม่ต้องแก้อะไร แต่ในโปรแกรมการจัดสระ/วรรณยุกต์มาจาก WPF (`TextShaper.cs`) ซึ่งไม่มีในเบราว์เซอร์ จึงต้องทำชุดใหม่ครั้งเดียวแล้วใช้กับทุกเครื่องมือในกลุ่ม 2:
1. จัดสระ/วรรณยุกต์ด้วย HarfBuzz (harfbuzzjs)
2. เขียนข้อความลง PDF ให้คัดลอก/ค้นหาได้ ตามวิธีของ `PdfTextWriter.cs`
3. ตัดบรรทัดไทยตามคำด้วย `Intl.Segmenter` ของเบราว์เซอร์
4. ฝังฟอนต์ Sarabun
5. อ่านข้อความไทยจาก PDF ตามกฎซ่อมลำดับใน `ToUnicodeRepair.cs`

ขั้น 0 ในข้อ 5.2 (ลองประโยคยากก่อน) ยังใช้เหมือนเดิม ส่วนข้อ 5.1–5.3 ต้องเขียนใหม่ตามตารางนี้ตอนเริ่มทำจริง

## สรุปหน้าแรก

1. **ทำได้:** รุ่นเว็บที่ทำงานในเบราว์เซอร์ล้วน ไฟล์ไม่ออกจากเครื่อง ฝากบน GitHub Pages เดิมได้ ไม่ต้องมีเซิร์ฟเวอร์
2. **แนะนำทาง JavaScript** (pdf.js + pdf-lib + harfbuzzjs + Tesseract.js) **ไม่แนะนำ Blazor** เพราะเอกสาร Microsoft ระบุว่า .NET ในเบราว์เซอร์ไม่รองรับ RSA/ECDSA/AES (ส่วนลายเซ็นกับการเข้ารหัสของ Core ใช้ไม่ได้) และ Core ผูกกับ PDFium ผ่าน P/Invoke 148 จุด ซึ่งต้อง build PDFium ใหม่ด้วย Emscripten รุ่นเดียวกับ .NET
3. **รุ่นแรก 5 อย่าง:** จัดหน้า (รวม/แยก/หมุน/เรียง/ลบ), เพิ่มข้อความไทย, ลายน้ำ, วางรูปลายเซ็น/ตรายาง, ใส่/ถอดรหัส · OCR ไทยเป็นอย่างที่ 6 ในรุ่นถัดไป
4. **เก็บไว้ในโปรแกรมเต็ม:** แก้ข้อความไทยเดิม, ลายเซ็นดิจิทัล .pfx + LTV, e-Tax, วัดระยะ DWG เป็นเหตุผลให้คนโหลดโปรแกรม
5. **จุดเสี่ยงที่สุด:** สระ/วรรณยุกต์ไทยลอยผิดที่ (pdf-lib ไม่ได้ทำ shaping ภาษาไทยให้ครบ) ต้องลองก่อนในขั้น 0
6. **ขนาดดาวน์โหลด:** ราว 3–4 MB ตอนเปิดครั้งแรก (OCR เพิ่ม ~4 MB เฉพาะตอนกดใช้)
7. **ขนาดงาน:** 9 ขั้น โค้ดราว 3,000–4,500 บรรทัด เป็นงานของ Codex เกือบทั้งหมด
8. **Ken ต้องตัดสินใจ 6 ข้อ** (ท้ายเอกสาร) ข้อสำคัญคือ จะทำก่อนหรือหลัง 2.0.0 เพราะขัดกับ "หลัง 2.0.0 ไม่เพิ่มฟีเจอร์"

---

## 1. Function ไหนทำในเบราว์เซอร์ได้

ระดับ: **ง่าย** = มีไลบรารีทำให้เกือบหมด · **กลาง** = ต้องเขียนส่วนสำคัญเอง · **ยาก** = งานใหญ่หรือขัดกับ "ไม่มีเซิร์ฟเวอร์"

| Function | ระดับ | ทำด้วยอะไร | หมายเหตุ |
|---|---|---|---|
| รวม / แยก / หมุน / เรียง / ลบหน้า | **ง่าย** | pdf-lib (`copyPages`, `removePage`, `setRotation`) + pdf.js ทำภาพย่อ | ไฟล์ที่มีรหัสผ่านต้องถอดก่อน เพราะ pdf-lib เปิดไฟล์เข้ารหัสไม่ได้ |
| ลายน้ำ | **ง่าย** (อังกฤษ) / **กลาง** (ไทย) | pdf-lib วาดข้อความ/รูป ความทึบ หมุน | ข้อความไทยต้องใช้ตัวจัดตำแหน่งตัวอักษรตัวเดียวกับ "เพิ่มข้อความไทย" |
| วางรูปลายเซ็น / ตรายาง | **ง่าย** | pdf-lib `embedPng/embedJpg` + หน้าจอลากวาง | PNG พื้นโปร่งใสได้เลย ส่วนลบพื้นขาวจากรูปถ่ายทำใน canvas |
| เพิ่มข้อความไทย | **กลาง** | harfbuzzjs (จัดสระ/วรรณยุกต์) + เขียน glyph ลง PDF เอง | ดูข้อ 2.3 ใช้แนวคิดเดียวกับ `PdfTextWriter.cs` ของ Core |
| OCR ไทย | **กลาง** | Tesseract.js + `tha.traineddata` (tessdata_fast 1.07 MB ตัวเดียวกับที่โปรแกรมเต็มใช้) | ช้ากว่าโปรแกรมเต็ม ต้องวางไฟล์ภาษาไว้บนเว็บเราเอง (`langPath`) ไม่ดึงจาก CDN · ชั้นข้อความที่ค้นหาได้ใช้วิธีของ `GlyphlessFont.cs` |
| บีบอัด | **กลาง–ยาก** | ถอดรูปด้วย pdf.js แล้วบีบเป็น JPEG ใน canvas + pdf-lib `useObjectStreams` | ผลไม่แน่นอน บางไฟล์ใหญ่ขึ้น ทำให้ความประทับใจแรกเสีย จึงไม่ใส่รุ่นแรก |
| ใส่ / ถอดรหัส PDF | **กลาง** | qpdf ที่ build เป็น WebAssembly (qpdf: Apache-2.0) หรือพอร์ต `CosCrypt.cs` เป็น TypeScript | WebCrypto มี AES-CBC และ SHA-2 แต่ **ไม่มี RC4 และ MD5** (ไฟล์รุ่นเก่า) ต้องใช้โค้ด JS เล็กๆ เพิ่ม |
| แก้ข้อความเดิมในไฟล์ (ไทย) | **ยาก** | ต้องพอร์ตตัวแยก content stream, ซ่อม ToUnicode, แทนฟอนต์ subset | เป็นจุดแข็งที่สุดของโปรแกรมเต็ม (`ToUnicodeRepair.cs`, `PdfiumDocument.TextSpans.cs`, `ThaiText.cs` รวมกว่า 1,400 บรรทัด) **เก็บไว้ในโปรแกรมเต็ม** |
| ลายเซ็นดิจิทัล .pfx (+LTV) | **ยาก** | PKI.js อ่าน PKCS#12 + สร้าง CMS, WebCrypto เซ็น RSA/RSA-PSS/ECDSA ได้ | เซ็นธรรมดาพอทำได้ แต่ **LTV ต้องดึง CRL/OCSP/ตราประทับเวลาจากเว็บของ CA** ซึ่งปกติไม่เปิด CORS ให้เบราว์เซอร์อ่าน (ต้องทดสอบ) ถ้าติดต้องมีเซิร์ฟเวอร์ตัวกลาง ซึ่งขัดกับจุดขาย และการให้ผู้ใช้ใส่กุญแจส่วนตัวในหน้าเว็บเป็นความเสี่ยงด้านความเชื่อใจ **เก็บไว้ในโปรแกรมเต็ม** |
| e-Tax PDF/A-3 + XML | **ยาก** | พอร์ต `TaxInvoice.cs` (สร้าง XML) + `PdfA.cs` (XMP, OutputIntent sRGB, ไฟล์แนบ `/AF`) | ทำได้ทางเทคนิค แต่ฟอร์มกรอกยาว ต้องฝังฟอนต์ไทยครบ และเป็นส่วนที่ต้องตรวจกับกรมสรรพากรซ้ำทุกครั้งที่แก้ **เก็บไว้ในโปรแกรมเต็ม** |
| วัดระยะ DWG | **ยาก** | ไม่มีตัวอ่าน DWG แบบ JavaScript ที่ใบอนุญาตใช้ได้ (LibreDWG เป็น GPL ห้ามใช้ตามกติกาโปรเจกต์) | ACadSharp เป็น .NET ล้วน ใช้ได้เฉพาะทาง Blazor **เก็บไว้ในโปรแกรมเต็ม** |

---

## 2. ตัวเลือกเทคโนโลยี

### 2.1 ตารางเทียบ

| ตัวเลือก | ใบอนุญาต | ขนาดดาวน์โหลด (วัดจริง 2026-11-11) | ข้อดี | ข้อเสีย |
|---|---|---|---|---|
| **pdf.js** (`pdfjs-dist` 6.5.438) | Apache-2.0 | `pdf.min.mjs` 0.47 MB + `pdf.worker.min.mjs` 1.27 MB | แสดงหน้า ภาพย่อ เปิดไฟล์ที่มีรหัสผ่านได้ ใช้ใน Firefox มานาน | แก้/บันทึกไฟล์ได้จำกัด ใช้เป็นตัวแสดงผลเป็นหลัก |
| **pdf-lib** (1.17.1) | MIT | 0.53 MB + `@pdf-lib/fontkit` 0.76 MB | จัดหน้า วาดข้อความ/รูป ฟอร์ม ไฟล์แนบ เขียนโครงสร้าง PDF ระดับล่างได้ | **ไม่รองรับไฟล์เข้ารหัส** (README เขียนไว้) · **รุ่นล่าสุดออก 2021-11-06** ไม่มีรุ่นใหม่ 5 ปี ต้องตรึงรุ่นและพร้อมแก้เอง · การจัดตำแหน่งสระ/วรรณยุกต์ไทยต้องพิสูจน์ (ข้อ 2.3) |
| **harfbuzzjs** (1.6.4) | MIT | ยังไม่ได้วัด (ไฟล์ wasm ตัวเดียว) | HarfBuzz ตัวเดียวกับที่ Chrome/Firefox ใช้จัดอักษรไทย แม่นที่สุด | ต้องเขียนตัวเขียน glyph ลง PDF เอง (มีแบบจาก `PdfTextWriter.cs` อยู่แล้ว) |
| **Tesseract.js** (7.0.0) | Apache-2.0 | core wasm (SIMD+LSTM) 2.86 MB + JS 0.17 MB + `tha` 1.07 MB | OCR ไทยในเบราว์เซอร์ ตั้ง `langPath`/`corePath` ให้ดึงจากเว็บเราเองได้ เก็บแคชใน IndexedDB | ช้ากว่าโปรแกรมเต็ม โหลดเพิ่ม ~4 MB จึงต้องโหลดเฉพาะตอนกดใช้ |
| **PDFium WebAssembly** (`pdfium-wasm.tgz` จาก bblanchon/pdfium-binaries `chromium/8152`) | PDFium: BSD-3/Apache-2.0 · repo: MIT | 2.70 MB (บีบอัด) | ตัวเดียวกับโปรแกรมเต็ม อ่านข้อความไทยเหมือนกัน | ผู้ทำเขียนไว้ว่า **"WebAssembly build is experimental"** ต้องเขียนตัวเชื่อม JS เอง รุ่นแรกยังไม่จำเป็น |
| **WebCrypto** (`crypto.subtle`) | มาในเบราว์เซอร์ | 0 | เซ็น RSASSA-PKCS1-v1_5 / RSA-PSS / ECDSA, AES-CBC/GCM, SHA-1/256/384/512, PBKDF2 · ใช้ได้เฉพาะ HTTPS (GitHub Pages เป็น HTTPS) | **ไม่อ่าน PKCS#12 (.pfx)** ต้องใช้ PKI.js (BSD-3-Clause) แกะก่อน · ไม่มี RC4/MD5 |
| **Blazor WebAssembly + `Yrk.PdfStudio.Core`** | MIT (.NET) | ยังไม่ได้วัด: runtime .NET + DLL ของ Core + PDFium wasm คาดว่ามากกว่าทาง JS หลายเท่า | ใช้โค้ด C# เดิมบางส่วนได้ (Cos*, e-Tax, ACadSharp) | ดูข้อ 2.2: crypto ส่วนใหญ่ใช้ไม่ได้, PDFium ต้อง build ใหม่, Tesseract NuGet เป็น native Windows, การจัดอักษรไทยอยู่ใน WPF ซึ่งไม่มีในเบราว์เซอร์ |

### 2.2 Blazor WebAssembly: ตรวจจากเอกสารทางการ

**P/Invoke ไป PDFium (ทำได้ทางทฤษฎี แต่เสี่ยง)**
- เอกสาร Blazor native dependencies: ใส่ `NativeFileReference` ได้ทั้ง `.c`, `.o`, `.a`, `.bc`, `.wasm` แล้วเรียกด้วย `[DllImport]` ได้ โดยโค้ด native จะถูก link เข้า `dotnet.wasm` แบบ static ต้องติดตั้ง .NET WebAssembly build tools (Emscripten)
- เงื่อนไขสำคัญจากเอกสาร: ไฟล์ที่ build มาแล้ว "typically must be built using the same version of Emscripten used to build the .NET WebAssembly runtime" ไฟล์ `pdfium-wasm.tgz` ของ bblanchon build ไว้ใช้เองตามลำพังด้วย Emscripten ของเขา จึงไม่น่าใช้ได้ตรงๆ มีแนวโน้มต้อง build PDFium เอง ซึ่งเป็นงานใหญ่
- callback จาก native กลับมา .NET ต้องเป็น `static` + `[UnmanagedCallersOnly]` (`PdfiumIo.cs`, `AppendedStream.cs` ใช้ callback อ่าน/เขียนไฟล์ ต้องตรวจทุกจุด)
- `PdfiumWorker.cs` สร้าง thread แยกสำหรับ PDFium ใน .NET บนเบราว์เซอร์ต้องเปลี่ยนเป็นทำงาน thread เดียว (การใช้หลาย thread ต้องตั้ง header พิเศษ ซึ่งเอกสาร GitHub Pages ไม่มีวิธีให้ตั้ง)

**Crypto (ใช้ไม่ได้เป็นส่วนใหญ่)**
- หน้า "Cross-platform cryptography" ของ .NET: บน Browser ได้แค่ SHA-1, SHA-2 (256/384/512) และ HMAC ของพวกนี้ ส่วน **MD5 ❌, AES-GCM ❌** และตาราง RSA, ECDSA, PKCS#12 ไม่มีคอลัมน์ Browser เลย
- หน้า breaking change ของ .NET 5 ระบุชัดว่า API crypto ที่ไม่รองรับบน WebAssembly จะโยน `PlatformNotSupportedException` เหลือใช้ได้แค่ `RandomNumberGenerator`, `IncrementalHash` และ SHA-1/SHA-2 และบอกว่า "ยังไม่มีทางเลี่ยงที่ดี"
- ผลกับ Core: `CosCrypt.cs`/`PdfSecurity.cs` (ใช้ `Aes.Create`, `MD5.HashData`, RC4) และ `Signatures/*` (`X509Certificate2`, `SignedCms`, `ECDsa`, `RSA`) ใช้ไม่ได้ ต้องย้ายไปเรียก WebCrypto ผ่าน JS interop ซึ่งเท่ากับเขียนใหม่อยู่ดี

**สรุป:** Blazor ได้ประโยชน์จริงแค่ส่วนที่เป็น C# ล้วนและไม่ใช้ crypto (ตัวอ่าน/เขียน PDF ของเราเอง, e-Tax XML, ACadSharp) แต่ 5 อย่างในรุ่นแรกไม่ต้องใช้ส่วนพวกนั้น จึงไม่คุ้มกับขนาดดาวน์โหลดและความเสี่ยงเรื่อง build

### 2.3 ภาษาไทยคือจุดที่ต้องพิสูจน์ก่อน

- โปรแกรมเต็มจัดสระ/วรรณยุกต์ไทยด้วย WPF (DirectWrite) ใน `src/Yrk.PdfStudio.App/Imaging/TextShaper.cs` แล้วส่ง glyph ที่จัดแล้วให้ `Core/Pdf/Text/PdfTextWriter.cs` เขียนเป็นข้อความจริงพร้อม ToUnicode (คอมเมนต์หัวคลาส `PdfTextWriter` เขียนว่า "Shaping … is done by the caller") ในเบราว์เซอร์ไม่มี WPF จึงต้องหาตัวจัดอักษรใหม่
- pdf-lib + fontkit: README ของ pdf-lib พูดแค่เรื่องรหัสอักขระ ไม่พูดเรื่อง shaping เลย จากที่รู้มา pdf-lib ใช้แค่ความกว้างของ glyph ไม่ใช้ค่าเลื่อนตำแหน่งของสระ/วรรณยุกต์ **(ยังไม่ได้ทดสอบ ต้องพิสูจน์ในขั้น 0)** ถ้าเป็นอย่างนั้นจริง ข้อความไทยที่มีสระบนกับวรรณยุกต์ซ้อนจะลอยผิดที่
- ทางที่แนะนำ: harfbuzzjs จัดอักษร → เขียน glyph ลง PDF เองแบบเดียวกับ `PdfTextWriter.cs` (ฟอนต์ Type0/Identity-H, รหัสแยกต่อคู่ glyph+ข้อความ เพื่อให้คัดลอกข้อความไทยได้ถูก) ใช้ฟอนต์ Sarabun ที่มีอยู่แล้ว (SIL OFL, 90 KB ต่อน้ำหนัก)

---

## 3. ส่วนไหนของ `Yrk.PdfStudio.Core` นำกลับมาใช้ได้

ดูจากโค้ดจริง (Core มี 25,324 บรรทัด, .NET 10)

### 3.1 ใช้ได้ทั้งไฟล์ ถ้าเลือก Blazor (C# ล้วน ไม่มี native ไม่มี crypto)

| โมดูล | ไฟล์ | หมายเหตุ |
|---|---|---|
| ตัวอ่าน/เขียน PDF ของเราเอง | `Pdf/Cos/*` (`CosParser`, `CosWriter`, `CosDocument`, `CosIncrementalUpdate`, `CosFilters`, `ContentStream`, `GlyphlessFont`, `PlacedContent` …) | ไม่ใช้ PDFium เลย |
| เขียนข้อความไทยเป็นข้อความจริง | `Pdf/Text/PdfTextWriter.cs`, `Pdf/Forms/PdfFormFont.cs` | ต้องมีตัวจัดอักษรมาแทน WPF |
| e-Tax | `Pdf/ETax/TaxInvoice.cs`, `ThaiAddressAssist.cs`, `thai-areas.txt`, `thai-postcodes.txt` | `PdfA.cs` ใช้ได้ แต่ฟอนต์มาจาก `WpfPdfAFontSource.cs` ของ App ต้องเปลี่ยน |
| ตัวช่วยอื่น | `Pdf/PageRanges.cs`, `Pdf/Text/AmountInWords.cs`, `Pdf/Measure/*` (ส่วนคำนวณ) | |
| DWG | `Pdf/Cad/CadToPdf.cs` (ACadSharp, MIT, C# ล้วน) | ทางเดียวที่จะมี DWG บนเว็บ |

### 3.2 ใช้ได้ถ้าเปลี่ยน crypto ไปเรียก WebCrypto

- `Pdf/Security/CosCrypt.cs`, `PdfSecurity.cs` (AES, MD5, RC4)
- `Pdf/Signatures/*` (`PdfSigner`, `CadesSignature`, `LongTermValidation`, `CrlValidation`, `PdfSignatureVerifier`, `DigitalIdFactory`) ใช้ `X509Certificate2`, `SignedCms`, `X509Chain` และ `HttpClient` ไปหา CA (ติด CORS ในเบราว์เซอร์)

### 3.3 ผูกกับ native หรือ Windows

| ส่วน | ไฟล์ | ผูกกับอะไร |
|---|---|---|
| PDFium | `Pdf/Pdfium/*` (`PdfiumNative.cs` มี `[DllImport]` 148 จุด, `PdfiumWorker.cs` thread แยก, `PdfTemporaryFiles.cs` ไฟล์ temp) | `pdfium.dll` จาก NuGet `bblanchon.PDFium.Win32` |
| OCR | `Pdf/Ocr/TesseractOcrEngine.cs`, `OcrLanguageData.cs` | NuGet `Tesseract` 5.2.0 (dll native ของ Windows), เก็บไฟล์ภาษาใน `%LOCALAPPDATA%` |
| บีบอัด | `Pdf/Compression/PdfCompressor.cs` | PDFsharp 6.2.4 (ตรึงรุ่น MIT) ต้องลองว่ารันในเบราว์เซอร์ได้ไหม |
| ฟอนต์อ้างอิง | `Pdf/Text/ToUnicodeRepair.cs` | อ่าน `*.ttf` จากโฟลเดอร์ `Assets/Fonts` ของโปรแกรม |
| อัปเดต | `Security/UpdateSignature.cs` (Core) + `App/Services/AppUpdater.cs`, `VerifiedUpdateSource.cs` | Velopack ไม่เกี่ยวกับเว็บ |
| DPAPI | `App/Services/Backup/BackupManifest.cs` (`ProtectedData.Protect/Unprotect`) | Windows เท่านั้น |
| MSIX | `App/Services/PackageIdentity.cs` | Windows เท่านั้น |
| หน้าจอและการจัดอักษรไทย | ทั้ง `Yrk.PdfStudio.App` (WPF) รวม `Imaging/TextShaper.cs` | WPF/DirectWrite |

### 3.4 ถ้าเลือกทาง JavaScript (แนะนำ) อะไรที่ "ใช้ซ้ำ" ได้

ไม่ได้ใช้โค้ด C# ตรงๆ แต่ใช้ความรู้และของที่พิสูจน์แล้ว:
- **แบบวิธีเขียนข้อความไทย** จาก `PdfTextWriter.cs` (รหัสต่อคู่ glyph+ข้อความ, `/CIDToGIDMap`, `/ToUnicode`) และ `GlyphlessFont.cs` สำหรับชั้นข้อความ OCR
- **ฟอนต์ Sarabun** 3 น้ำหนัก (SIL OFL) จาก `src/Yrk.PdfStudio.App/Assets/Fonts/`
- **ขั้นตอนเข้ารหัส** จาก `CosCrypt.cs` เป็นต้นแบบ ถ้าไม่ใช้ qpdf
- **Core ใช้เป็นตัวตรวจผลของเว็บ:** โปรแกรมเล็กที่อ้าง `Yrk.PdfStudio.Core.dll` (แบบที่ใช้อยู่แล้วตอนอ่านข้อความ PDF) เปิดไฟล์ที่เว็บสร้าง แล้วตรวจว่าข้อความไทยที่ดึงออกมาตรงกับที่พิมพ์ จำนวนหน้า การหมุน และรหัสผ่านถูก วิธีนี้จับสระลอยและ ToUnicode ผิดได้อัตโนมัติ

---

## 4. ที่ฝากเว็บ: GitHub Pages ที่มีอยู่

**รองรับ แต่ต้องเปลี่ยนวิธีทำหน้าเว็บส่วนนี้**

| เรื่อง | ข้อมูล (เอกสาร GitHub) | ผลกับ Web Lite |
|---|---|---|
| ขนาดเว็บ | ไม่เกิน 1 GB | Lite ใช้ราว 10 MB สบาย |
| แบนด์วิดท์ | soft limit 100 GB/เดือน | ผู้ใช้ 1 คนโหลดครั้งแรก ~4 MB (OCR อีก ~4 MB) ≈ 12,000+ ครั้งเปิดต่อเดือนก่อนชนเพดาน หลังจากนั้นแคชในเครื่อง |
| ขนาดไฟล์ | push ด้วย git ได้ถึง 100 MiB · **อัปโหลดผ่านหน้าเว็บ GitHub ได้ไม่เกิน 25 MiB ต่อไฟล์** | ทุกไฟล์ของ Lite เล็กกว่า 3 MB อัปโหลดแบบเดิมของ Ken ได้ แต่ **จำนวนไฟล์เยอะขึ้น** (ราว 15–25 ไฟล์) |
| deploy | build นานเกิน 10 นาทีจะหมดเวลา, 10 ครั้ง/ชั่วโมง | ไม่มีปัญหา |
| ข้อห้าม | ห้ามใช้เป็นเว็บขายของ/SaaS เชิงพาณิชย์ และห้ามใช้รับรหัสผ่านหรือบัตรเครดิต | โปรแกรมฟรีไม่ติด · รหัสผ่าน PDF ไม่ได้ส่งไปไหน แต่ควรเขียนบอกชัด |
| header | เอกสาร limits ไม่มีวิธีตั้ง HTTP header เอง | ใช้ `<meta http-equiv="Content-Security-Policy">` แทนได้ · ไม่ใช้ wasm หลาย thread |

**ความเป็นส่วนตัว**
- GitHub เขียนไว้ในหน้า About GitHub Pages ว่า IP ของผู้เข้าเว็บ "is logged and stored for security purposes" ทุกคน ไม่ว่าล็อกอินหรือไม่ เหมือนหน้าดาวน์โหลดที่มีอยู่ตอนนี้ ต้องเขียนในนโยบายความเป็นส่วนตัวให้ตรง
- ไม่มี analytics, ไม่มีคุกกี้, ไม่โหลดอะไรจากโดเมนอื่น (ไลบรารีทุกตัววางบนเว็บเราเอง ตรึงรุ่นและตรวจ SHA-256 ตอน build แบบเดียวกับ `make-thai-postcodes.ps1`)
- ใส่ CSP `default-src 'self'; connect-src 'self'` ทำให้หน้าเว็บส่งข้อมูลไปที่อื่นไม่ได้ทางเทคนิค ไม่ใช่แค่สัญญา คนที่รู้เรื่องเปิด DevTools ตรวจเองได้
- ไฟล์อยู่ในหน่วยความจำของแท็บ ปิดแท็บแล้วหาย ไม่เก็บใน IndexedDB (ยกเว้นไฟล์ภาษา OCR ซึ่งไม่ใช่ข้อมูลผู้ใช้)

**ขัดกับกติกาหน้าเว็บเดิม 1 ข้อ:** PROJECT_NOTES บอกว่าหน้าเว็บ "ไฟล์เดียวฝังรูปทั้งหมด" Lite ทำเป็นไฟล์เดียวไม่ได้ (wasm, worker, ไฟล์ภาษา) จึงต้องเป็นโฟลเดอร์ `lite/` แยก ใช้สคริปต์ build แยก ส่วนหน้าดาวน์โหลดหลักยังเป็นไฟล์เดียวเหมือนเดิม และกติกา "ไม่โหลดจากที่อื่น" ยังคงอยู่ (ทุกอย่างมาจากโดเมนเดียวกัน)

---

## 5. ข้อเสนอ

### 5.1 ชุด Function รุ่นแรก

| # | Function | ทำไมเลือก |
|---|---|---|
| 1 | จัดหน้า: รวม / แยก / หมุน / เรียง / ลบ | คนค้นหาบ่อยที่สุด ง่ายที่สุด ได้ภาพย่อของทุกหน้าไปใช้กับ Function อื่น |
| 2 | เพิ่มข้อความไทย | จุดขาย "ภาษาไทยไม่เพี้ยน" เห็นผลทันที ตัวจัดอักษรไทยที่ทำขั้นนี้ใช้ต่อกับข้อ 3 |
| 3 | ลายน้ำ (ไทย/อังกฤษ/รูป) | ใช้ตัวจัดอักษรเดียวกับข้อ 2 งานเพิ่มน้อย |
| 4 | วางรูปลายเซ็น / ตรายาง | งานเอกสารไทยใช้บ่อย และเป็นทางต่อไป "ลายเซ็นดิจิทัลจริงอยู่ในโปรแกรมเต็ม" |
| 5 | ใส่ / ถอดรหัสผ่าน | ไฟล์ราชการ/ธนาคารมีรหัสบ่อย และทำให้ Function 1–4 ใช้กับไฟล์พวกนี้ได้ |
| 6 (รุ่นถัดไป) | OCR ไทย | ดึงคนได้มาก แต่โหลดเพิ่ม ~4 MB และช้า ทำหลังรุ่นแรกนิ่ง |

ทุกหน้าผลลัพธ์มีกล่องเล็กๆ "ต้องการแก้ข้อความเดิม เซ็นดิจิทัล หรือออก e-Tax? โหลด YRK PDF ฟรี" ลิงก์ไปหน้าดาวน์โหลดหลัก

### 5.2 ขั้นตอนย่อย (แบบ plan.md)

โครง: โค้ดต้นฉบับอยู่ `docs/release-repo/lite-src/` (ไม่ใช้ Node/Vite เป็น JavaScript module ธรรมดา ไลบรารีดาวน์โหลดตอน build และตรวจ SHA-256) → `build\build-lite.ps1` สร้างผลลัพธ์ไปที่ `docs/release-repo/site/lite/` → Ken อัปโหลดเป็น `docs/lite/` ของ repo ปล่อยรุ่น

| ขั้น | งาน | ไฟล์ | สิ่งที่ต้องได้ | วิธีทดสอบ | รุ่น |
|---|---|---|---|---|---|
| 0 | **ทดลองภาษาไทย (spike)** เทียบ pdf-lib+fontkit กับ harfbuzzjs ด้วยประโยคยาก ("ปั้น", "กี่", "ญี่ปุ่น", "ฐ์", "น้ำ") | หน้าเดียวใน scratchpad ไม่ commit | ตัดสินว่าใช้ตัวไหน | ดูภาพด้วยตาใน Chrome/Edge/Firefox + Acrobat + ดึงข้อความด้วยโปรแกรมเล็กที่อ้าง Core | Claude (Opus) ทำเอง เป็นการตัดสินใจออกแบบ |
| 1 | โครงโปรเจกต์ + สคริปต์ build + ดาวน์โหลดไลบรารีแบบตรึง hash + CSP | `lite-src/index.html`, `lite-src/app.js`, `lite-src/style.css`, `build/build-lite.ps1`, `build/lite-vendor.json` | เปิดหน้าได้ ไม่มี request ไปโดเมนอื่น | เปิดใน browser pane ดู network ว่ามีแต่ same-origin, hash ผิดแล้วสคริปต์หยุด | gpt-6.1-sol · medium |
| 2 | เปิดไฟล์ + ภาพย่อ (pdf.js) + ถามรหัสผ่าน + บันทึกไฟล์ | `lite-src/viewer.js`, `lite-src/save.js` | ลากไฟล์เข้า เห็นภาพย่อทุกหน้า ดาวน์โหลดคืนได้ | ไฟล์ 1/100/500 หน้า (สร้างเองด้วย Core), ไฟล์มีรหัส | gpt-6.1-sol · medium |
| 3 | จัดหน้า: รวม แยก หมุน เรียง (ลาก) ลบ | `lite-src/pages.js` | ทำได้ครบ 5 อย่าง ลายเซ็นดิจิทัลเดิมเตือนว่าจะหาย | โปรแกรมตรวจที่อ้าง Core เทียบจำนวนหน้า ลำดับ การหมุน | gpt-6.1-sol · medium |
| 4 | ตัวเขียนข้อความไทย (ตามผลขั้น 0) + ฝัง Sarabun แบบ subset + ToUnicode | `lite-src/thai-text.js` | ข้อความไทยวางถูกที่ คัดลอกออกมาได้ถูก | ชุดประโยคยาก 30 ประโยค ดึงข้อความด้วย Core ต้องตรงทุกตัว, ดูด้วยตาใน Acrobat | gpt-6.1-sol · **high** (ข้อความไทยใน PDF) |
| 5 | เพิ่มข้อความ + ลายน้ำ (ขนาด สี ความทึบ หมุน ทุกหน้า/บางหน้า) | `lite-src/text-tool.js`, `lite-src/watermark.js` | ใช้ได้ทั้งไทย/อังกฤษ/รูป | เหมือนขั้น 4 + ช่วงหน้า (ใช้กติกาเดียวกับ `PageRanges.cs`) | gpt-6.1-sol · medium |
| 6 | วางรูปลายเซ็น/ตรายาง (ลาก ย่อ หมุน ลบพื้นขาว) | `lite-src/stamp.js` | PNG โปร่งใสวางถูกตำแหน่ง ทุกขนาดหน้า และหน้าที่หมุนอยู่ | ไฟล์หน้า A4/Letter/แนวนอน/หมุน 90° | gpt-6.1-sol · medium |
| 7 | ใส่/ถอดรหัส (qpdf wasm หรือพอร์ต CosCrypt ตามที่ Ken เลือก) | `lite-src/crypto.js` | ไฟล์ที่เว็บเข้ารหัสเปิดใน Acrobat และ YRK ได้ ถอดไฟล์ AES-128/256 และ RC4 ได้ | ไฟล์ทดสอบที่ Core สร้างทุกแบบ + เปิดด้วย Core | gpt-6.1-sol · **high** · Claude ตรวจ diff ส่วนความปลอดภัยเอง |
| 8 | หน้าอังกฤษ + ลิงก์จากหน้าดาวน์โหลดหลัก + แก้นโยบายความเป็นส่วนตัว (IP ของ GitHub, ไม่มี analytics) | `lite-src/en/`, `site-src/index.html`, `site-src/en/index.html`, `build/export-privacy.ps1` ตามที่ต้องแก้ | ไทย/อังกฤษครบคู่กัน นโยบายในโปรแกรมตรงกับเว็บ | `build\build-site.ps1` ผ่าน, `check-translations.ps1` | gpt-6-luna · low (แปล) · นโยบาย Claude ตรวจ |
| 9 | ตรวจรอบสุดท้าย | — | ไม่มี request ออกนอกโดเมน, มือถือ 375 px ใช้ได้, ไฟล์ 200 MB ไม่ค้าง (หรือขึ้นข้อความ) | browser pane + Codex `--sandbox read-only` ตรวจ diff | Claude + Codex read-only |

สถานะ (ใช้ตอนทำจริง):
- [ ] 0 ทดลองภาษาไทย
- [ ] 1 โครงโปรเจกต์
- [ ] 2 เปิดไฟล์/ภาพย่อ
- [ ] 3 จัดหน้า
- [ ] 4 ตัวเขียนข้อความไทย
- [ ] 5 ข้อความ + ลายน้ำ
- [ ] 6 ลายเซ็นรูป/ตรายาง
- [ ] 7 ใส่/ถอดรหัส
- [ ] 8 หน้าอังกฤษ + นโยบาย
- [ ] 9 ตรวจรอบสุดท้าย

### 5.3 ขนาดงาน (ประมาณ)

- โค้ดใหม่ราว 3,000–4,500 บรรทัด (JS/HTML/CSS) + สคริปต์ build ~150 บรรทัด + โปรแกรมตรวจที่อ้าง Core ~300 บรรทัด
- ขั้นหนักคือ 4 (ภาษาไทย) และ 7 (เข้ารหัส) ราวครึ่งหนึ่งของงานทั้งหมด
- เทียบกับรุ่น 1.2.x หนึ่งรุ่น: ประมาณ 1–1.5 รุ่น
- ดาวน์โหลดครั้งแรก: pdf.js 1.74 MB + pdf-lib 0.53 MB + (fontkit 0.76 MB หรือ harfbuzzjs) + Sarabun 0.09–0.27 MB + qpdf wasm (ยังไม่ได้วัด) ≈ 3–4 MB · OCR โหลดเพิ่มเฉพาะตอนใช้ ≈ 4 MB

### 5.4 ความเสี่ยง

| ความเสี่ยง | ผล | ทางลด |
|---|---|---|
| สระ/วรรณยุกต์ไทยลอยผิดที่ | ทำลายจุดขายหลัก | ขั้น 0 ก่อนเริ่ม ถ้าทั้งสองทางไม่ผ่านให้หยุดหรือตัดข้อความไทยออก |
| pdf-lib ไม่มีรุ่นใหม่ตั้งแต่ 2021 | ถ้าเจอบั๊ก ต้องแก้เอง | ตรึงรุ่น เก็บ patch ไว้ในสคริปต์ build ใช้เฉพาะส่วนที่จำเป็น |
| เบราว์เซอร์มือถือหน่วยความจำน้อย | ไฟล์ใหญ่แครชแท็บ | จำกัดขนาด/จำนวนหน้า แสดงข้อความแนะนำโปรแกรมเต็ม |
| งานดูแล 2 ฐานโค้ด | เวลาของ Ken และโควตา | ใช้แค่ 5 อย่าง ไม่เพิ่มตามโปรแกรมเต็ม |
| ขัดกับ "หลัง 2.0.0 หยุดเพิ่มฟีเจอร์" | เลื่อนงานหลัก | ให้ Ken ตัดสินใจลำดับ (ข้อ 5.5) |
| ผู้ใช้คิดว่ารุ่นเว็บคือทั้งหมด | ไม่โหลดโปรแกรมเต็ม | กล่องชวนโหลดบนหน้าผลลัพธ์ และตารางเทียบ Lite กับตัวเต็ม |
| คนทำเว็บปลอมเลียนแบบแล้วอัปโหลดไฟล์จริง | ผู้ใช้เสียความเชื่อใจ | ใช้โดเมน `pdf.yrklab.com/lite` ที่จะตั้งใน 2.0.0 และบอกให้ตรวจโดเมน |
| อัปโหลดหลายไฟล์ผ่านหน้าเว็บ GitHub | ลืมไฟล์ เว็บพัง | สคริปต์ build ทำรายการไฟล์ + hash ให้ตรวจหลังอัปโหลด (แบบเดียวกับหน้าเว็บตอนนี้) |

### 5.5 สิ่งที่ Ken ต้องตัดสินใจ

1. **ทำเมื่อไหร่:** (ก) หลัง 2.0.0 เป็นข้อยกเว้นของ "ไม่เพิ่มฟีเจอร์" เพราะเป็นอีกช่องทาง ไม่ใช่ฟีเจอร์ของโปรแกรม (ข) ระหว่าง 1.2.x คู่ขนาน (ค) ไม่ทำ · Claude แนะนำ (ก) ปล่อยพร้อมหรือหลังโดเมน `pdf.yrklab.com` ไม่นาน
2. **ชุด Function รุ่นแรก:** ตามข้อ 5.1 หรือเปลี่ยน (เช่น เอา OCR ไทยเข้ารุ่นแรกแทนรหัสผ่าน)
3. **การเข้ารหัส:** qpdf wasm (งานน้อยกว่า ไฟล์ใหญ่กว่า) หรือพอร์ต `CosCrypt.cs` (ควบคุมเองได้ ตรงกับโปรแกรมเต็ม)
4. **ที่อยู่เว็บ:** `…github.io/yrk-easy-pdf-release/lite/` ไปก่อน หรือรอ `pdf.yrklab.com/lite/`
5. **ยอมให้หน้า Lite เป็นหลายไฟล์** (ยกเว้นกติกา "หน้าเว็บไฟล์เดียว" เฉพาะโฟลเดอร์ `lite/`)
6. **ชื่อ:** "YRK PDF Web Lite" หรือชื่ออื่น และจะติดป้าย "ไฟล์ไม่ออกจากเครื่องของคุณ" ที่หน้าแรกแค่ไหน

---

## แหล่งอ้างอิง

เอกสารทางการ (ตรวจ 2026-11-11)
- .NET Cross-platform cryptography (คอลัมน์ Browser): https://learn.microsoft.com/en-us/dotnet/standard/security/cross-platform-cryptography
- .NET 5 breaking change: System.Security.Cryptography APIs not supported on Blazor WebAssembly: https://learn.microsoft.com/en-us/dotnet/core/compatibility/cryptography/5.0/cryptography-apis-not-supported-on-blazor-webassembly
- Blazor WebAssembly native dependencies (`NativeFileReference`, Emscripten): https://learn.microsoft.com/en-us/aspnet/core/blazor/webassembly-native-dependencies
- MDN SubtleCrypto (อัลกอริทึม, ใช้ได้เฉพาะ HTTPS): https://developer.mozilla.org/en-US/docs/Web/API/SubtleCrypto
- GitHub Pages limits: https://docs.github.com/en/pages/getting-started-with-github-pages/github-pages-limits
- About GitHub Pages (การเก็บ IP ผู้เข้าเว็บ): https://docs.github.com/en/pages/getting-started-with-github-pages/about-github-pages
- About large files on GitHub (100 MiB / 25 MiB): https://docs.github.com/en/repositories/working-with-files/managing-large-files/about-large-files-on-github

ไลบรารี (ใบอนุญาตจาก repo/npm, ขนาดวัดจาก jsDelivr)
- pdf.js: https://github.com/mozilla/pdf.js (Apache-2.0)
- pdf-lib: https://github.com/Hopding/pdf-lib (MIT, 1.17.1 ออก 2021-11-06 ตาม https://registry.npmjs.org/pdf-lib)
- @pdf-lib/fontkit: https://www.npmjs.com/package/@pdf-lib/fontkit (MIT)
- harfbuzzjs: https://github.com/harfbuzz/harfbuzzjs (MIT)
- Tesseract.js: https://github.com/naptha/tesseract.js (Apache-2.0) · ตัวเลือก `langPath`/`corePath`/`cacheMethod`: https://github.com/naptha/tesseract.js/blob/master/docs/api.md
- ไฟล์ภาษาไทย tessdata_fast: https://github.com/tesseract-ocr/tessdata_fast
- PDFium WebAssembly (experimental): https://github.com/bblanchon/pdfium-binaries
- PKI.js: https://github.com/PeculiarVentures/PKI.js (BSD-3-Clause)
- qpdf: https://github.com/qpdf/qpdf (Apache-2.0)

โค้ดในโปรเจกต์ที่อ้างถึง: `src/Yrk.PdfStudio.Core/Yrk.PdfStudio.Core.csproj`, `Pdf/Pdfium/PdfiumNative.cs`, `Pdf/Pdfium/PdfiumWorker.cs`, `Pdf/Text/PdfTextWriter.cs`, `Pdf/Cos/GlyphlessFont.cs`, `Pdf/Security/CosCrypt.cs`, `Pdf/Ocr/OcrLanguageData.cs`, `src/Yrk.PdfStudio.App/Imaging/TextShaper.cs`, `src/Yrk.PdfStudio.App/Services/Backup/BackupManifest.cs`, `THIRD-PARTY-NOTICES.md`
