# แผน 1.2.8: รุ่นทดลองก่อน Store (Snapshot + ตรวจรอบสุดท้าย + ล็อกโค้ด + เอกสาร)

## ที่มา
- Ken 2026-12-05: 1.2.7 แก้ด่วน (ปล่อยแล้ว 2026-12-05) → **1.2.8 รุ่นทดลองก่อน Store** → **2.0.0 Store = โค้ดเดียวกับ 1.2.8** เปลี่ยนแค่เลขรุ่น; **ไม่มี 1.2.9**
- แผนเดิมของ 1.2.7 (รายละเอียดขั้น 8–18, ผลตรวจ, ส่งต่อ) ดูได้จาก git history ของไฟล์นี้ commit `214bc38` ขั้นที่อ้าง "แผนเดิมขั้น X" หมายถึงไฟล์นั้น
- เป้าหมาย: งานตรวจที่เหลือทั้งหมดเสร็จ + บั๊กที่รู้แล้วแก้ครบ + Snapshot → ล็อกโค้ด → ภาพ/คู่มือ/เว็บ/แพ็กเกจ Store จากโค้ดชุดเดียว → ปล่อย GitHub แล้วรอความเห็น 1–2 สัปดาห์

## หลักที่ใช้ทั้งรุ่น
- **ฟีเจอร์ใหม่ตัวเดียว = Snapshot** นอกนั้นแก้บั๊ก สคริปต์ และเอกสารเท่านั้น; คำขอฟีเจอร์จากผู้ใช้ไปหลัง 2.0.0
- **ล็อกโค้ด** = จบขั้น 8; ภาพหน้าจอ คู่มือ และแพ็กเกจ Store ทำหลังจากนั้นเท่านั้น ถ้าต้องแก้โค้ดหลังล็อก ให้ตรวจซ้ำตามขั้น 8 และดูว่าภาพไหนต้องถ่ายใหม่
- บั๊กที่เจอระหว่างตรวจ: จดใน `docs/audit/findings.md` ก่อน แล้วแก้รวมในขั้น 8 (ยกเว้นข้อที่บล็อกการตรวจต่อ)
- ทุกขั้นที่แก้โค้ด: เทสต์ทั้งชุดผ่าน; implementer build แบบ `-p:RunAnalyzers=false` ระหว่างทำ Claude build เปิด analyzers ตอนท้าย (0 คำเตือน); ส่วนความปลอดภัย (อัปเดต เข้ารหัส ปิดทับ ลายเซ็น ลบ/เขียนทับไฟล์ผู้ใช้) Claude อ่าน diff เองทุกบรรทัด
- ข้อมูลสังเคราะห์เท่านั้นกับทุกอย่างที่เข้า repo (fixture ภาพ log findings); ไฟล์ของ Ken/ผู้ใช้ใช้ทดสอบในเครื่องเท่านั้น
- UiDriver ใช้เมาส์/คีย์บอร์ดของ Ken: บอกก่อนทุกชุดพร้อมเวลาประมาณ แล้วรอ Ken ตอบ
- prompt ส่ง Codex เรื่องความปลอดภัยใช้คำว่า "ความทนทาน" (Codex ปฏิเสธคำว่า exploit/vulnerability)
- **เหตุหยุดปล่อย:** ข้อมูลผู้ใช้หาย, ลายเซ็นผิด/ตรวจผิด, ปิดทับรั่ว, อัปเดตผิดช่องทาง

## ขั้น 0: บันทึกแผน (Claude)
- แทน `plan.md` ด้วยแผนนี้ แล้ว commit

---
## ช่วง A: แก้โค้ดก่อนล็อก (เริ่มได้ทันที)

## ขั้น 1: ปุ่ม Snapshot — implementer (`gpt-6.2-sol` · medium), Claude ตรวจ diff + ภาพ
สเปกหลักตาม `docs/design/post-2.0-workspace-and-snapshot-brief.md` ส่วน B
- **พฤติกรรม:** เครื่องมือ Snapshot → ลากกรอบในหน้าเดียว → คัดลอกภาพเข้าคลิปบอร์ดทันที (PNG + DIB วางได้ใน LINE/Word/Paint) แถบสถานะ "คัดลอกภาพแล้ว"; แถบลอยใกล้กรอบ: คัดลอกอีกครั้ง / บันทึกเป็น PNG… / ความละเอียด 150–**200 (ค่าเริ่มต้น)**–300 dpi (ไม่ขึ้นกับระดับซูม); Esc ยกเลิกระหว่างลากและปล่อยเครื่องมือ (กติกาเดียวกับ B-012); ไม่แตะไฟล์ PDF ไม่มีเลิกทำ
- **Claude ตัดสินข้อที่ brief เปิดไว้:**
  - **สิทธิ์ไฟล์:** ใช้ `EnsureAllowedAsync(PdfPermissions.Copy, …)` ตัวเดียวกับส่งออกข้อความ (`MainViewModel.Export.cs`) — ไฟล์ปิดสิทธิ์คัดลอกจะถามรหัสเจ้าของแบบเดิม ไม่ได้รหัส = ไม่คัดลอก พร้อมข้อความแถบสถานะ
  - **เนื้อหาที่วาด:** วาดจากเอกสารที่เปิดอยู่ผ่าน PDFium ที่ dpi ที่เลือก แล้ว**ทาสีดำทับกรอบปิดทับที่ยังไม่ได้ใช้** (`_redactionMarks`) ทุกอันที่ซ้อนกับพื้นที่ — ห้ามมีข้อมูลใต้กรอบปิดทับหลุดออกไปในภาพ; ชิ้นที่วางแต่ยังไม่บันทึก (ลายเซ็น ข้อความ) ไม่อยู่ในภาพ และแถบสถานะบอกสั้นๆ เมื่อมีของค้างบันทึก
  - ไฟล์มีรหัสเปิด: ใช้เอกสารที่ถอดแล้วในหน่วยความจำ ห้ามเขียน PDF ไม่เข้ารหัสลงดิสก์เพิ่ม
- **บันทึก PNG:** ชื่อเริ่มต้น `<ชื่อไฟล์> หน้า <n>.png` / `<name> page <n>.png` ตามภาษา UI; กล่องบันทึกของระบบถามก่อนทับ (ไม่เขียนทับเงียบ)
- **หน้าตา:** ปุ่มในแถบเครื่องมือ (ไอคอน + tooltip + `AutomationProperties.Name` th/en), คีย์ลัดถ้าไม่ชนของเดิม, ธีมสว่าง/มืด/High Contrast ใช้สีจาก resource, แถบลอยไม่ล้นขอบหน้าต่าง (กติกา B-017), จอ 1366×768
- **เทสต์:** ViewModel (ขนาดภาพตาม dpi, กรอบข้ามหน้าถูกตัดที่ขอบหน้า, Esc ยกเลิก, ไฟล์ปิดสิทธิ์คัดลอก), render จริงกับไฟล์ corpus ที่มีกรอบปิดทับ (พิกเซลใต้กรอบต้องดำ), ชื่อไฟล์เริ่มต้น th/en, UIA name, `check-translations.ps1` ไม่เพิ่มจากค่าฐาน 57
- **เอกสาร:** แถวใหม่ `F-…` ใน `docs/audit/function-inventory.md` (ใครตรวจ = เทสต์ + agent); คู่มือทำในขั้น 10
- Claude ดูภาพ `tools/WindowRenderer` th/en สว่าง/มืด และอ่าน diff ส่วนปิดทับ/สิทธิ์ไฟล์เองทุกบรรทัด

## ขั้น 2: บั๊กที่รู้แล้ว — implementer (รุ่นตามข้อ), Claude ตรวจ diff
- **2a B-047 ฟอนต์/ขนาดตอนแก้ข้อความเดิม** (`gpt-6.2-sol` · high: ข้อความไทยใน PDF) — `ResolveFamily` แทน THSarabunNew/THSarabunPSK (รวมชื่อ subset `ABCDEF+…`) ด้วย Sarabun ที่แถมมา; `MatchSize` เทียบความสูงหมึกจริงของ glyph แทน `line.Bounds.Height` ที่มาจาก ascent/descent; เทสต์ไฟล์สังเคราะห์ฟอนต์ไทย ascent สูงว่าได้ขนาดใกล้ของเดิม (เป้าจากการลองของ Ken: TH Sarabun New 16 ≈ Sarabun 10.5) และไฟล์ละติน/Leelawadee เดิมขนาดไม่เปลี่ยน; Ken ยืนยันกับไฟล์ Word จริงในขั้น 6
- **2b B-040 ไฟล์ถูกแก้บนดิสก์ระหว่างเปิด** (`gpt-6.2-sol` · high, Claude อ่าน diff ทุกบรรทัด: เขียนทับไฟล์ผู้ใช้) — จำขนาด + เวลาแก้ไข (และ hash ถ้าไฟล์ไม่ใหญ่) ตอนเปิด/บันทึก; (1) เปิดไฟล์ที่มีแท็บอยู่แล้ว (N-002) แต่ไฟล์บนดิสก์เปลี่ยน → ถาม "ไฟล์ถูกเปลี่ยนจากที่อื่น: เปิดฉบับใหม่ / ใช้แท็บเดิม" (2) บันทึกทับเมื่อไฟล์บนดิสก์เปลี่ยน → ถาม "บันทึกทับ / บันทึกเป็นไฟล์ใหม่… / ยกเลิก" ค่าเริ่มต้น = บันทึกเป็นไฟล์ใหม่; ห้ามบันทึกทับเงียบ; ข้อความ th/en + รหัส error ถ้าเข้าแบบเดิม; เทสต์ทั้งสองทาง + ไฟล์ไม่เปลี่ยนต้องไม่ถาม
- **2c B-041 hybrid xref** (`gpt-6.2-sol` · high: ตัวอ่าน COS, Claude อ่าน diff ทุกบรรทัดของ `CosDocument`) — ใน revision เดียวกัน รายการจาก `/XRefStm` ชนะตาราง classic สำหรับ object ที่ stream ระบุ (ตามที่ qpdf ทำ); ห้ามผ่อนการตรวจ offset/ขอบเขต; เทสต์ไฟล์สังเคราะห์ที่ตารางกับ stream ขัดกัน + เทสต์ข้ามฟีเจอร์ COS เดิม (`WordPdfEditingTests`) ผ่านหมด
- **2d B-046 กรอบแก้ข้อความค้างเมื่อสลับเครื่องมือเร็วมาก** (`gpt-6.2-sol` · medium) — ทางออกจากโหมดแก้ข้อความซ่อนกรอบที่ยังไม่แก้ทุกกรณี รวมกรอบที่เปิดเสร็จหลัง `CurrentTool` เปลี่ยน (ตรวจซ้ำจุดที่ c9bbba2 แก้ B-043); เทสต์ ViewModel จำลองลำดับนี้
- **2e ข้อความ EN ผลบีบอัดหลายไฟล์** "…from the copy" → "copies" เมื่อหลายไฟล์ (Claude แก้เอง เล็ก)
- **2f B-048 จุดที่ B-040 ยังหลุด จากการตรวจของ Codex** (`gpt-6.2-sol` · high: เขียนทับไฟล์ผู้ใช้/การเข้ารหัส, Claude อ่าน diff ทุกบรรทัด) — (1) เมื่อไฟล์บนดิสก์เปลี่ยน การตรวจสิทธิ์/รหัสและการบันทึกต้องใช้เอกสารที่เปิดอยู่ (การเข้ารหัสเดิม) ไม่ใช่ไฟล์ใหม่บนดิสก์ (2) Save As/รวมไฟล์/PDF/A ที่ปลายทางเป็นไฟล์ที่เปิดอยู่ในแท็บใดก็ตามและเปลี่ยนบนดิสก์ ต้องถามแบบ B-040 (3) ตรวจลายนิ้วมือไฟล์ซ้ำทันทีก่อน `File.Move` (ช่วงที่เหลือหลังจากนั้นรับไว้เหมือน 3b; ขนาด+เวลาเท่าเดิมแต่เนื้อหาต่างรับไว้) (4) ลบไฟล์ชั่วคราวไม่สำเร็จให้แจ้งในแถบสถานะ; เทสต์ใน `AppDiskVersionTests.cs` ครบทุกข้อ
- **2c หมายเหตุหลังตรวจ:** ทดสอบจริงแล้ว qpdf 12.4.2 และ PDFium ของแอปใช้ตารางเมื่อขัดกับ stream ใน revision เดียวกัน จึงย้อน 2c กลับเป็นพฤติกรรมเดิม (B-041 ไม่แก้)
- ลำดับส่ง: (2a) → (2b) → (2c+2d); อัปเดตสถานะใน `findings.md` "แก้แล้ว (2x, commit …)"

## ขั้น 3: งานค้างที่ดึงเข้า 1.2.8 (L)
- **3a Schematron e-Tax** — Claude + implementer (`gpt-6-luna` · low สำหรับสคริปต์): หาตัวประมวลผล XSLT 2.0 ที่สัญญาไม่ใช่ GPL ใช้เป็นเครื่องมือภายนอก (ไม่ฝังในโปรแกรม; Ken ยืนยันก่อนดาวน์โหลด) แล้วต่อ `tools/Interop/validate-etax-xsd.ps1` ให้ตรวจ `.sch` ของ ETDA 2.0 กับไฟล์ e-Tax 29 ไฟล์จากเทสต์; ไม่ผ่าน = บั๊กใน `findings.md`
  - เครื่องมือ (Ken อนุญาตดาวน์โหลด 2026-12-06, อยู่นอก repo ที่ `D:/Software Project/YRK-tools`): Saxon-HE 13.1 (MPL-2.0) + xmlresolver 6.1.0 (Apache-2.0) จาก Maven Central ที่ `saxon/`, SchXslt 1.10.1 (Maven Central, แตกไว้ที่ `schxslt/x/xslt`), `XMLSchemaV2.zip` จาก etax.rd.go.th (แตกไว้ที่ `rd-schema/x/XMLSchemaV2/ETDA/data/standard`: .sch 6 ชุด + XSD); ทดสอบแล้ว: `java -cp "saxon/Saxon-HE-13.1.jar;saxon/xmlresolver-6.1.0.jar" net.sf.saxon.Transform -s:<X>_Schematron_2p0.sch -xsl:schxslt/x/xslt/2.0/pipeline-for-svrl.xsl -o:<out>.xsl schxslt.compile.default-query-binding=xslt2` คอมไพล์ได้ครบ 6 ชุด (ไฟล์ .sch ไม่ระบุ queryBinding)
- **3b ความเสี่ยงที่ "รับไว้" 2 ข้อ** — Claude: (1) ช่วงเวลาระหว่างตรวจปลายทางกับย้ายไฟล์ (2) reparse point; อ่านโค้ดจุดนั้นเอง ตัดสินว่ารับไว้ (จดเหตุผลใน PROJECT_NOTES) หรือแก้ (ส่ง implementer `gpt-6.2-sol` · high ในขั้น 8)
- **3c สคริปต์ .ps1 ข้อความไทยเพี้ยนใน PowerShell 5.1** — implementer (`gpt-6-luna` · low): บันทึก .ps1 ที่มีภาษาไทยเป็น UTF-8 BOM หรือตั้ง `[Console]::OutputEncoding`; เทสต์: รัน `check-interop.ps1` / `check-translations.ps1` ใน PowerShell 5.1 อ่านไทยได้; ห้ามแตะ `release*.ps1` นอกจากการ encoding (Claude ดู diff)
- **3d license ค้าง** — Claude: เทียบรายชื่อโค้ดใน `pdfium.dll` 8152 กับ LICENSE ของ pdfium-binaries รุ่นนั้น และสัญญา CSUtilities/CSMath ใน repo ต้นทางของ ACadSharp 3.8.35; อัปเดต `docs/audit/notices-check.md` (แก้ `THIRD-PARTY-NOTICES.md` ในขั้น 10)
- **3e SignPath** — ไม่ทำ เว้นแต่ผู้ใช้ 1.2.7/1.2.8 แจ้งเรื่อง SmartScreen (จดผลในขั้น 4)

---
## ช่วง B: ตรวจ (ขนานกับช่วง A ได้ เมื่อมีของให้ตรวจ)

## ขั้น 4: รวมความเห็นผู้ใช้ 1.2.6/1.2.7 (แผนเดิมขั้น 9) — Claude คัด, implementer แก้
- ราว 8–15 ธ.ค.: รวม GitHub issues / Ko-fi / `support@yrklab.com`; Claude แยกบั๊ก (→ `findings.md` → แก้ในขั้น 8 หรือก่อนถ้าร้ายแรง) กับคำขอฟีเจอร์ (→ หลัง 2.0.0)

## ขั้น 5: ซ้อมใบงานคนจริง + คนจริง 1–2 คน (แผนเดิมขั้น 13) — Claude (UiDriver), Ken หาคน
- หลังขั้น 1 เสร็จ: Claude เดินตาม `docs/audit/user-tasks.md` ด้วย UiDriver กับ build ล่าสุด (บอก Ken ก่อน ~15–30 นาที) เก็บบั๊กชัดๆ ลง `findings.md`; เพิ่มงาน Snapshot 1 ข้อในใบงาน
- Ken หาคนจริง 1–2 คน ติดตั้งรุ่น GitHub ล่าสุดบนเครื่องจริง ข้อหลัก ~30 นาที/คน ไม่ช่วยระหว่างทำ จดจุดที่ติด/เวลา (สรุปไม่มีข้อมูลระบุตัวตน)

## ขั้น 6: Ken ทดสอบเอง + VM (แผนเดิมขั้น 8 ส่วนที่เหลือ + 11) — Ken, Claude สรุปผล
- VM `Win11-Test`: ยืนยัน Guest Additions, ทำ `docs/audit/install-matrix.md` ทุกแถว ด้วยตัวติดตั้งจาก build ทดสอบ + แพ็กเกจ Store จาก `build/make-store-msix.ps1`, รัน WACK (ต้อง admin)
- จอ 1366×768 บน VM: หน้าต่าง Digital ID (B-014/B-026), หน้าต่างสแกน (B-023), แถบลอย Snapshot; ไอคอนไฟล์ .ai/.dxf หลังอัปเดตจากรุ่นเก่า (B-045)
- เครื่องสแกน Toshiba (ถาด/สองหน้า), เครื่องพิมพ์, ใบรับรองจริง, High Contrast, สองจอที่ขยายต่างกัน, OCR ตรวจทานคำกับสแกนคุณภาพต่ำ (N-005), About ภาษาอังกฤษ
- ไฟล์ Word จริง: ขนาด/ฟอนต์หลังแก้ B-047

### ขั้น 6a: แก้ B-052 ใส่ Visual C++ runtime ไว้ในโปรแกรม (Ken เลือก 2026-12-07) — implementer (Claude เขียนเอง เพราะ Codex หมดโควตาถึง 2026-12-10 14:38), แชตหลักตรวจ diff
- **ที่มาของไฟล์:** `MSVCP140.dll`, `VCRUNTIME140.dll`, `VCRUNTIME140_1.dll` (x64) จาก `VC\Redist\MSVC\<รุ่น>\x64\Microsoft.VC143.CRT` ของ Visual Studio Build Tools 2022 ซึ่งเป็น "Distributable Code" ที่ Microsoft อนุญาตให้แจกแบบ app-local ห้ามคัดลอกจาก `System32` และไม่ commit ไฟล์ DLL ลง repo
  - เครื่อง Ken ยังไม่มี Visual Studio → ต้องติดตั้ง Build Tools 2022 (ส่วน MSVC v143) ก่อน **ขออนุญาต Ken ก่อนดาวน์โหลด**
- **ไฟล์ที่แก้:**
  - `src/Yrk.PdfStudio.App/Yrk.PdfStudio.App.csproj`: target หลัง Publish คัดลอก 3 ไฟล์ไปไว้ข้าง `YrkEasyPdf.exe` (Windows ค้นโฟลเดอร์แอปก่อน System32) หาโฟลเดอร์ผ่าน `vswhere` หรือ property `YrkVcRedistDir`; ไม่เจอ → publish ล้มพร้อมข้อความชัด (เฉพาะ publish win-x64 ไม่กระทบ `dotnet build`/เทสต์)
  - `build/release.ps1`: เอา `--framework vcredist143-…` ออก, เช็กว่า publish มี 3 ไฟล์และลายเซ็น Microsoft ถูกต้องก่อน pack; `sign.ps1` ต้องไม่เซ็นทับไฟล์ที่ Microsoft เซ็นไว้แล้ว
  - `build/make-store-msix.ps1`: เช็กแบบเดียวกันใน layout
  - `THIRD-PARTY-NOTICES.md` (+ `licenses/` ถ้าต้องมีข้อความ): แถว Microsoft Visual C++ Redistributable 14.x
  - `docs/ARCHITECTURE.md:400` และ `docs/audit/findings.md` B-052 → แก้แล้ว
- **ทดสอบ:**
  - เทสต์ทั้งชุดผ่าน; publish win-x64 แล้วมี 3 ไฟล์ข้าง exe
  - VM จาก snapshot `Accounts` (ยังไม่มี VC++): Tester2 ไม่ใช่ admin ติดตั้ง Setup ใหม่ได้โดยไม่มี UAC แล้ว OCR ไฟล์สมมติได้ (I-01 ซ้ำ)
  - VM สะอาด: ติดตั้ง MSIX ทดสอบแล้ว OCR ได้ (S-01)
  - เครื่องที่มี VC++ รุ่นใหม่กว่าอยู่แล้ว (เครื่อง Ken): OCR ยังได้ตามเดิม
- **ข้อควรระวัง:** ผู้ใช้เดิมที่อัปเดตจาก 1.2.7 ยังมี VC++ ทั้งเครื่องอยู่ ไม่กระทบ; ไม่ลบ VC++ ออกจากเครื่องผู้ใช้

### ขั้น 6b: แก้ B-053 ตัวถอนถามก่อนลบข้อมูล (Ken เลือก 2026-12-07 "ให้ตัวถอนถาม") — Claude เขียนเอง (Codex หมดโควตา), ส่ง Codex ตรวจหลัง 2026-12-10
- `Services/UninstallData.cs` + `Program.cs` (hook `OnBeforeUninstallFastCallback`): กล่องถาม ใช่/ไม่ สองภาษา ปุ่มเริ่มต้น = ไม่ (เก็บ); Velopack ตัด hook ที่ 30 วินาที จึงรอคำตอบ 25 วินาที ไม่ตอบ = เก็บ
- ลบเฉพาะ `%LOCALAPPDATA%\YRK\EasyPdf` (และ `YRK` ถ้าว่าง) ไม่ลบเมื่อตั้ง `YRK_EASYPDF_DATA_DIR`; ไม่ตาม junction/symlink; ไม่แตะไฟล์ในโฟลเดอร์ของผู้ใช้
- ทดสอบ: `UninstallDataTests` (6 ข้อ) + เทสต์ทั้งชุด; VM: ถอนแล้วกด ไม่ → ข้อมูลอยู่ (I-06), กด ใช่ → โฟลเดอร์หาย (I-08), ไม่ตอบ → เก็บ

### ขั้น 6d: แก้ B-054 รุ่น Store ↔ GitHub ใช้โฟลเดอร์ข้อมูลร่วมกัน (Ken เลือก ก. 2026-12-09 "แก้ข้อความ+ปุ่ม ไม่ย้ายข้อมูล") — implementer (Claude เขียนเอง เพราะ Codex หมดโควตาถึง 2026-12-10 14:38), แชตหลักตรวจ diff, ส่ง Codex ตรวจพร้อม 6a/6b
ข้อเท็จจริงจาก VM: เมื่อ `%LOCALAPPDATA%\YRK\EasyPdf` มีอยู่ก่อน รุ่น Store (MSIX) เขียนข้อมูลลงโฟลเดอร์นั้นตรงๆ ไม่ไปที่ `Packages\<family>\LocalCache\Local\YRK\EasyPdf` และถอนรุ่น Store แล้วข้อมูลไม่หาย; เครื่องที่ไม่มีโฟลเดอร์เดิม ข้อมูลอยู่ใน LocalCache และหายตอนถอน
- `Services/PackageIdentity.cs`: เพิ่ม `SharesDataWithWebsiteVersion` (หรือชื่อใกล้เคียง) = มี identity และโฟลเดอร์ legacy มีอยู่; แบบ internal รับ `localAppData` + `directoryExists` ให้เทสต์ได้เหมือน `GetDataFolders`; เปลี่ยนลำดับ `GetDataFolders` เมื่อมี legacy ให้ legacy มาก่อน (เป็นที่เก็บจริง)
- `Views/PrivacyDialog.xaml.cs`:
  - คำเตือนการถอน 3 แบบ: ไม่มี identity = ข้อความเดิม; มี identity + ใช้โฟลเดอร์ร่วม = ข้อความใหม่ "This copy keeps its data in the same folder as the version installed from the YRK PDF website, so uninstalling the Microsoft Store version does not delete it. Open the data folder to delete files you no longer need."; มี identity ไม่ร่วม = ข้อความ Store เดิม; (รุ่น build Store ที่ไม่มี identity ถือเป็นแบบไม่มี identity เพราะข้อมูลไม่ถูกลบตอนถอน)
  - ปุ่มเปิดโฟลเดอร์: เปิดเฉพาะโฟลเดอร์ที่มีอยู่และมีไฟล์อย่างน้อยหนึ่งไฟล์ (ค้นลึก); ถ้าไม่มีเลยให้สร้างและเปิดโฟลเดอร์แรกเท่านั้น; แยกตรรกะเลือกโฟลเดอร์ไปไว้ใน `PackageIdentity` (internal, รับ delegate ตรวจว่ามีไฟล์) ให้เทสต์ได้
- `Services/UninstallData.cs` (ความปลอดภัย: ลบไฟล์ผู้ใช้ — แชตหลักตรวจละเอียด): ถ้าพบโฟลเดอร์ `%LOCALAPPDATA%\Packages\YannakornRujikornsupavit.YRKPDF_*` (รุ่น Store ติดตั้ง/เคยรัน) เพิ่มบรรทัดในคำถามทั้งไทยและอังกฤษว่ารุ่น Microsoft Store ในเครื่องนี้ใช้ข้อมูลชุดเดียวกัน ถ้าลบ รุ่น Store จะไม่เห็นข้อมูลนี้ด้วย; ไม่เปลี่ยนค่าเริ่มต้น (ไม่ = เก็บ) และไม่เปลี่ยนสิ่งที่ลบ; `Question` รับพารามิเตอร์ bool ให้เทสต์ได้
- `Localization/th.json`: แปลข้อความใหม่ (ห้ามแก้ข้อความอื่น)
- ทดสอบ: เทสต์ใน `PackageIdentityTests` (ลำดับโฟลเดอร์, ตรวจโฟลเดอร์ร่วม, เลือกโฟลเดอร์ที่จะเปิด 3 กรณี) + `UninstallDataTests` (คำถามมี/ไม่มีบรรทัดรุ่น Store) + เทสต์ทั้งชุด + เทสต์คีย์แปลครบ; VM (ภายหลัง, เมื่อ Ken พร้อม): S-03/S-09/S-10 บนเครื่องที่มีรุ่น GitHub ก่อน
- ไม่ทำ: ย้าย/คัดลอกข้อมูล, เปลี่ยนที่เก็บข้อมูลของรุ่นใด, แก้คู่มือ (ขั้น 10 ใช้ข้อมูลนี้)

## ขั้น 7: ตรวจทุกฟังก์ชันรอบสุดท้าย — Claude + subagent
- `function-inventory.md` ทุกแถว (รวม Snapshot) มีผลจาก build ปัจจุบัน: เทสต์ / agent / Ken พร้อม commit ที่ตรวจ
- เดินเส้นทาง UiDriver ใน `docs/audit/ui-routes.md` ซ้ำทั้งหมด + เส้นทาง Snapshot (บอก Ken ก่อนทุกชุด)
- รัน `check-interop.ps1` (qpdf + veraPDF) + `validate-etax-xsd.ps1` (+ Schematron จาก 3a) กับไฟล์ผลลัพธ์ corpus ใหม่

## ขั้น 8: แก้ที่เจอ + ล็อกโค้ด — implementer (`gpt-6.2-sol` · medium/high), แชตหลักตรวจ
- แก้ทุกข้อใน `findings.md` ที่ยังเปิด; ข้อที่ไม่แก้ต้องมีเหตุผลและ Ken เห็นด้วย
- `Directory.Build.props` → 1.2.8 (แพ็กเกจ Store `1.2.8.0`)
- ด่าน: เทสต์ทั้งชุด 3 รอบติด, analyzers 0, `check-licenses.ps1`, `check-translations.ps1`, `export-privacy.ps1 -Check`, `test-release-draft.ps1`; เดินเส้นทาง/แถว VM ที่กระทบซ้ำ; Codex read-only (`gpt-6.2-sol` · high) ตรวจ diff ตั้งแต่ tag 1.2.7 เทียบแผนนี้ + Claude อ่านส่วนความปลอดภัยเอง; ไม่มีเหตุหยุดปล่อยค้าง
- R24 รุ่น Store บน VM (เปิดไฟล์ → ข้อความไทย → ลงนาม Digital ID ทดสอบ → บันทึก → เปิดใหม่): Ken เดินด้วยมือพร้อมแถว install-matrix ของ build โค้ดล็อก (Ken เลือก 2026-12-10; สั่งคลิกบนหน้าเอกสารใน VM อัตโนมัติไม่ได้) ต้องให้ Ken กด UAC ตอนติดตั้งใบรับรองทดสอบ
- จด **commit โค้ดล็อก** ใน PROJECT_NOTES และสถานะด้านล่าง

---
## ช่วง C: เอกสาร + Store + ปล่อย (หลังล็อกโค้ด)

## ขั้น 9: ภาพหน้าจอใหม่ทั้งหมด (แผนเดิมขั้น 15) — implementer (`gpt-6.2-sol` · medium สคริปต์) + Claude ตรวจทุกภาพ
- ชุดเดียวใช้คู่มือ หน้าเว็บ Store: th/en สว่าง (มืดเฉพาะภาพโชว์), ขนาดตาม `docs/store/listing.md`, ไอคอนใหม่, ภาพ Snapshot, `comment.jpg` ที่ค้าง; ข้อมูลสมมติเท่านั้น ไม่มี path ส่วนตัว

## ขั้น 10: คู่มือ + หน้าเว็บ + README + notices (แผนเดิมขั้น 16) — implementer (`gpt-6.2-sol` · medium), แปล `gpt-6-luna` · low
- คู่มือ th/en ครบตาม inventory + บท Snapshot + วิธีย้าย GitHub → Store + เตือนข้อมูลหายตอนถอนรุ่น Store + `support@yrklab.com` + หมายเหตุ Edge (B-035) + บท "ข้อกฎหมาย ข้อจำกัด และคำเตือน" พร้อม anchor แล้วให้ลิงก์ใน About (`OnOpenLegalNotes`) ชี้ anchor นั้น ลบ TODO
- งานกฎหมายที่ยกมา: notice ไฟล์ Windows SDK (ข้อ 2.a), notice ฟอนต์ IBM Plex Sans Thai (OFL), ผล 3d, footer เว็บ (ไม่รับประกัน + เครื่องหมายการค้า + ลิงก์ LICENSE/notices/บทกฎหมาย), สะกด "licences" ให้เหมือนกัน, จัดบรรทัด NOTICE ใน About, ติ๊กตาราง C ใน `license-audit.md` ครบ, เทียบปลายทางเครือข่ายกับนโยบายความเป็นส่วนตัว (I-09/S-11)
- หน้าเว็บ `site-src` th/en แล้ว `build\build-site.ps1`; README ทั้งสอง repo, `SECURITY.md`, `docs/store/listing.md`
- ตรวจ: Claude อ่าน diff, Ken อ่านคู่มือ PDF ที่ build แล้ว; ถ้านโยบายบนเว็บเก่า อัปโหลดหน้านโยบายก่อนขั้น 11
- จด **commit สำหรับแพ็กเกจ** (= โค้ดล็อก + เอกสารสุดท้าย)

## ขั้น 11: แพ็กเกจ Store + WACK + ส่ง private audience (แผนเดิมขั้น 17) — แชตหลัก, Ken ยืนยันทุกขั้น
- `.msixupload` จาก commit สำหรับแพ็กเกจ, WACK ตัวที่จะส่งจริง, ตรวจ `pdf.yrklab.com/#support` และนโยบาย th/en ออนไลน์
- Ken กรอก draft Store + ภาพขั้น 9, private audience (known user group) แล้วส่ง; เผื่อ 2 รอบตรวจ × 3 วันทำการ
- ผ่านแล้ว: ติดตั้งจาก Store ได้ทั้งเครื่องที่มีรุ่น GitHub (ข้อมูลเดิมครบ ไม่มี Velopack ปุ่มสนับสนุนเปิดเว็บ) และ VM สะอาด
- ชื่อที่จองหมดอายุราว **2027-03-01** (เตือน 2027-02-01)

## ขั้น 12: ปล่อย 1.2.8 ทาง GitHub (แผนเดิมขั้น 18) — แชตหลัก, Ken ยืนยันทุกขั้น
- เริ่มเมื่อขั้น 11 ติดตั้งจาก Store จริงได้แล้ว
- release notes th/en (`gpt-6-luna` · low), Codex read-only ตรวจส่วนที่เปลี่ยนหลังด่านขั้น 8, ทดสอบ feed 1.2.7 → 1.2.8 ตาม `docs/release-checklist.md`, ปล่อยไฟล์ชุดที่ทดสอบแล้วด้วย `release-draft.ps1` (Snapshot → Upload → VerifyDraft → Open)
- หลังปล่อย: build-site, push, PROJECT_NOTES หัวข้อ `### 1.2.8`, รอความเห็น 1–2 สัปดาห์ → 2.0.0
- หลังปล่อย (Ken สั่ง 2026-12-10): commit บรีฟใน `docs/design/` (เช่น `post-2.0-measure-guides-brief.md`, `post-2.0-workspace-and-snapshot-brief.md`) แล้ว push พร้อมกันทีเดียว โฟลเดอร์นี้อยู่ใน `.gitignore` จึงต้องใช้ `git add -f` หรือถาม Ken ว่าจะเอาบรรทัดนั้นออกไหม และตรวจก่อนว่าไม่มีข้อมูลส่วนตัว

## ด่านของ 2.0.0 (จดไว้ ไม่ทำในรุ่นนี้)
- โค้ดเดียวกับ 1.2.8 เปลี่ยนแค่เลขรุ่น; แก้ได้เฉพาะบั๊กร้ายแรงจริงพร้อมเทสต์เฉพาะจุด ข้ออื่นไป 2.0.1
- รันตรวจ 3 ชั้นซ้ำ → ส่ง Store product เดิมแล้วเปลี่ยน audience เป็น public → ปล่อย GitHub วันเดียวกัน; ปุ่ม Store บนเว็บขึ้นเมื่อบัญชีทั่วไปติดตั้งได้จริง
- ไม่ทำ (Ken 2026-12-05): Windows on ARM, ฟังก์ชันระยะยาวที่ไม่จำเป็น, พื้นที่ทำงานแบบแถบข้าง — เว้นแต่ผู้ใช้ขอ

## ส่งงาน
- ช่วง A: implementer (1) → (2a) → (2b) → (2c+2d); Claude ทำ 2e, 3b, 3d ระหว่างรอ; (3a+3c) ส่งพร้อมกันได้
- ช่วง B: ขั้น 4 ตามวันที่ความเห็นเข้ามา; ขั้น 5–6 หลังขั้น 1–2 เสร็จ; ขั้น 7 หลังขั้น 4–6
- ช่วง C: ตามลำดับ 9 → 12

## สถานะ
- [x] ขั้น 0 บันทึกแผน
- [x] ขั้น 1 Snapshot (เทสต์ 4127+ ผ่าน, analyzers 0, คำแปล 57; ภาพแถบลอยดูตอน UiDriver ขั้น 5, วางใน LINE/Word/Paint จริงให้ Ken ลองขั้น 6)
- [x] ขั้น 2 บั๊กที่รู้แล้ว
  - [x] 2a B-047 ฟอนต์/ขนาดแก้ข้อความ (เทสต์ 4140 ผ่าน, analyzers 0; Ken ยืนยันไฟล์ Word จริงขั้น 6; หมายเหตุ: ImportRestartTests และเทสต์ UI อื่นล้มเป็นครั้งคราวด้วย "does not have a resource identified by the URI" — สาเหตุจริงคือ UserDataLocationTests โหลด YrkEasyPdf.dll สำเนาที่สองใน AssemblyLoadContext แล้ว WPF จำ assembly ผิดตัวตามชื่อ ขึ้นกับลำดับเทสต์ (ยืนยันว่าเกิดที่ HEAD ก่อน 2f ด้วย); แก้แล้วให้เรียก InstanceId ตรงๆ)
  - [x] 2b B-040 ไฟล์ถูกแก้บนดิสก์
  - [x] 2c B-041 hybrid xref (ย้อนกลับ: qpdf+PDFium ใช้ตาราง)
  - [x] 2d B-046 กรอบแก้ข้อความค้าง
  - [x] 2e ข้อความ EN "copies"
  - [x] 2f B-048 จุดที่ B-040 ยังหลุด จากการตรวจของ Codex
- [x] ขั้น 3 งานค้าง
  - [x] 3a Schematron
  - [x] 3b ความเสี่ยงที่รับไว้ 2 ข้อ (รับไว้ถาวร เหตุผลใน PROJECT_NOTES "การตัดสินใจเรื่องโครงสร้าง")
  - [x] 3c .ps1 ข้อความไทย (มีไฟล์เดียวที่มีภาษาไทยและไม่มี BOM: `tools/Interop/check-interop.ps1` → ใส่ UTF-8 BOM แล้ว PowerShell 5.1 อ่านถูก; .ps1 อื่นเป็น ASCII หรือมี BOM อยู่แล้ว)
  - [x] 3d license PDFium/CSUtilities (CSUtilities+CSMath MIT ยืนยันแล้ว; PDFium ไม่มีไลบรารีใหม่ ยืนยันจากแพ็กจริงในขั้น 10 ต้องให้ Ken อนุญาตดาวน์โหลด — ดู notices-check.md)
  - [x] 3e SignPath (ไม่ทำ เว้นแต่ผู้ใช้แจ้ง)
- [ ] ขั้น 4 ความเห็นผู้ใช้ 1.2.6/1.2.7
- [ ] ขั้น 5 ซ้อมใบงาน + คนจริง
  - [x] Claude ซ้อมด้วย UiDriver 2026-12-07 (Release 11ddef9): งาน 1, 2, 3, 6 และ Snapshot (งานที่ 7 ใหม่) สำเร็จ ตรวจผลด้วย qpdf + pdftotext; ข้ามงาน 4 (VM) และ 5 (สแกนเนอร์); จด B-050, B-051, N-007; แก้ที่อยู่ภาคผนวก ข. ให้เลือกได้จริง
  - [x] แก้ B-051 (8dad308), B-050 (336d49b, คำต่อท้ายชื่อไฟล์เป็นไทยเมื่อ UI ไทย — Ken เลือก), N-007 (cc3fab5); เทสต์ทั้งชุด 4211 ผ่าน/11 ข้าม/0 ล้ม; ยืนยันในแอปจริงด้วย UiDriver 2026-12-07 (Release e6f5995, ไฟล์สมมติจาก `tools/UiDriver/make-contract.ps1`) ผ่านครบ; push แล้ว
  - [ ] คนจริง 1–2 คน (Ken)
- [ ] ขั้น 6 Ken + VM
  - [x] VM I-01 (ไม่ผ่าน → B-052), I-02 บางส่วน — 2026-12-07
  - [x] 6a แก้ B-052 (VC++ app-local) แล้วทดสอบ I-01/S-01 ซ้ำ (c73a632; เทสต์ 4214 ผ่าน; VM ไม่มี VC++: Setup ไม่มี UAC + OCR ได้, MSIX OCR ได้; ติดตั้ง VS Build Tools 2022 บนเครื่อง Ken แล้ว)
  - [x] I-03 ผ่าน, I-06 บางส่วน (B-053 ตัวถอนไม่ถาม), I-07 ผ่าน, I-08 ทำไม่ได้ (B-053), S-01 ผ่าน — 2026-12-07
  - [x] 6b แก้ B-053 ตัวถอนถาม (d42e45f; เทสต์ใหม่ 6 ตัวผ่าน; VM: ไม่ → เก็บ, ไม่ตอบ → เก็บ, ใช่ → ลบหมด = I-06/I-08 ผ่าน) — 2026-12-07; รอ Codex ตรวจโค้ดหลัง 2026-12-10
  - [x] 6c รัน VM แถว I-02, I-04, I-09, S-03–S-11, D-01 (1366×768) ผ่าน — 2026-12-08; พบ B-054 (Store↔GitHub ใช้โฟลเดอร์ข้อมูลร่วมกัน) รอ Ken เลือกทางแก้
  - [x] 6d แก้ B-054 ข้อความ+ปุ่มโฟลเดอร์+คำถามตัวถอน (Ken เลือก ก. 2026-12-09) — Claude เขียนเอง; เทสต์ทั้งชุดรอบแรก 4224 ผ่าน/11 ข้าม/1 ล้ม (ตัวกันขอบเขต LocalApplicationData เพราะค้นใน UninstallData → ย้ายไป PackageIdentity แล้ว), รันเทสต์ที่เกี่ยวข้องซ้ำ 92 ผ่าน/0 ล้ม; เพิ่ม c8a6f59 (หน้า Privacy ไม่ล้มถ้า Windows ตอบ LocalAppData ผิดปกติ) แล้วทั้งชุด 4225 ผ่าน/11 ข้าม/0 ล้ม — 2026-12-09; **ยังไม่ push: Ken ให้รอ Codex ตรวจ B-052/B-053/B-054 ก่อน (หลัง 2026-12-10 14:38)**; VM 2026-12-09 (vmtest.4 + MSIX ทดสอบ): คำเตือน, ปุ่มเปิดโฟลเดอร์ (หน้าต่างเดียว), คำถามตัวถอนมีบรรทัดรุ่น Store — ผ่าน
  - [ ] S-02 WACK: ใน VM ยังสรุปไม่ได้ (ขาด UnionMetadata, ตัวทดสอบ DPI error) — รันใหม่บนเครื่องที่มี SDK ครบ หรือดูผลตอนส่ง Partner Center
  - [x] I-05 อัปเกรดจาก 1.1.9 ด้วย Setup 1.2.8-vmtest.3: ข้อมูลครบ เซ็นด้วย ID เดิมได้ — 2026-12-08
- [ ] ขั้น 7 ตรวจทุกฟังก์ชันรอบสุดท้าย
  - [x] 7a ตรวจอัตโนมัติ 2026-12-09 (โค้ด @ c8a6f59): qpdf --check 231/231 (37 ไฟล์มีรหัสตรวจด้วยรหัสของเทสต์), veraPDF PDF/A-3U e-Tax ผ่าน + XML ที่ฝังผ่าน XSD, XML e-Tax 24 ไฟล์ผ่าน XSD 24/24 + Schematron 24/24; function-inventory แถวที่ตรวจด้วยเทสต์ 96 แถว ใส่ผลจาก TRX (4225 ผ่าน/11 ข้าม/0 ล้ม ทุก class ที่อ้างมีเทสต์ผ่าน ไม่มีล้ม)
  - [ ] 7b เดินเส้นทาง UiDriver R01–R25 + Snapshot (65 แถว agent + F-VIEW-020 ส่วน agent) — บอก Ken ก่อนทุกชุด
    - 2026-12-09 เดินแล้ว 60 แถวผ่าน (FILE-018 ผ่านบางส่วน) + Snapshot ผ่าน; CONV-013/014 ผ่านหลัง Ken อนุญาตดาวน์โหลด OCR (รวม 62 แถวผ่าน); 2026-12-10 R15 SCAN-007/010 ผ่านด้วย Debug fake scanner (รวม 64 แถว) และยืนยันแก้ B-055/B-061; ค้าง R23/R24 Store บน VM; บั๊กใหม่ B-055–B-061, N-008 (B-058, B-061 ระดับกลาง)
  - [ ] 7c แถว Ken 12 แถว
  - [x] interop ล่วงหน้า (2026-12-07, HEAD dc3ea77): qpdf --check ผ่าน 231/231 ไฟล์ corpus (37 ไฟล์มีรหัสผ่านตรวจด้วยรหัสของเทสต์), veraPDF PDF/A-3U + XSD ผ่าน e-Tax 4 ไฟล์; แก้ check-interop.ps1 ที่ส่ง $null เป็น namespace (XML ไม่ผ่านทุกครั้ง)
  - [x] ดูซ้ำ: หน้าต่าง e-Tax กด "ยกเลิก" แล้วไม่ปิด — **ไม่ใช่บั๊ก** (เทสต์ 2026-12-07 ใน `ControlInteractionTests`: ปุ่มยกเลิกปิดทันทีทั้งค่าที่ถูกและไม่ถูก; Esc ครั้งที่ 1 ยกเลิกการแก้เซลล์ ครั้งที่ 2 ยกเลิกแถวใหม่ ครั้งที่ 3 ปิดหน้าต่าง ตามปกติของ DataGrid; เทสต์ทั้งชุด 4214 ผ่าน) เดิม: หน้าต่าง e-Tax กด "ยกเลิก" แล้วไม่ปิด ขณะช่องในตารางรายการยังอยู่ในโหมดแก้ไข (เห็นตอน UiDriver 2026-12-07 ยังไม่ยืนยันว่าเป็นบั๊ก) — อ่านโค้ด 2026-12-07: ปุ่มยกเลิกเป็น `IsCancel="True"` ไม่มีโค้ดใดกันการปิด (`ETaxInvoiceDialog.xaml.cs` ไม่มี Closing/e.Cancel) น่าจะเป็น Esc ครั้งแรกถูก DataGrid ใช้ยกเลิกการแก้เซลล์ตามปกติของ WPF ต้องกดสองครั้ง; ยังไม่มีเทสต์ยกเลิกของหน้าต่างนี้ → ลองซ้ำด้วย UiDriver ในขั้น 7 ทั้งกด Esc และคลิกปุ่ม
- [ ] ขั้น 8 แก้ที่เจอ + ล็อกโค้ด (commit: ____)
- [ ] ขั้น 9 ภาพหน้าจอ
- [ ] ขั้น 10 คู่มือ/เว็บ/README/notices (commit สำหรับแพ็กเกจ: ____)
- [ ] ขั้น 11 Store private audience
- [ ] ขั้น 12 ปล่อย 1.2.8

## ข้อควรระวัง (ยกมาจาก 1.2.7)
- PdfSharp คงที่ 6.2.4 (6.5 เป็น AGPL); แพ็กเกจใหม่ต้องผ่าน `check-licenses.ps1`
- ประกาศเฉพาะ `support@yrklab.com` ห้ามประกาศ Gmail ปลายทาง
- ใบรับรองทดสอบ `-TestSign` อยู่ `%LOCALAPPDATA%\YRK-test-cert` ห้าม commit
- VM: host เปิด Memory Integrity → VirtualBox ช้า/จอดำ แก้ด้วย `VBoxManage controlvm Win11-Test reset` (การปิด Memory Integrity Ken ตัดสินเอง)
- เทสต์ build รุ่น Store ต้องตั้ง `YRK_RUN_STORE_BUILD_TEST=1`; build เปิด analyzers ~15–25 นาที อย่ารันซ้อนกัน
- ตรวจ interop ซ้ำ: ตั้ง `$env:YRK_CORPUS_KEEP_DIR` (path เต็ม) รันเทสต์ `CorpusFunctionRoundTripTests|ETaxTests` แล้ว `check-interop.ps1 -PdfDir <โฟลเดอร์>`; สคีมา ETDA อยู่ `C:\Users\Public\etda-etax-schema`
- worktree `keen-ellis` (เอกสาร Web Lite) ยังไม่ merge ห้ามลบ

