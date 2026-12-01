# แผน 1.2.6: แข็งแรง (แก้โค้ด ไม่มีฟีเจอร์ใหม่)

## ที่มา
- roadmap 7 รุ่น (Ken 2026-11-23): 1.2.6 แข็งแรง → 1.2.7 ตรวจรอบสุดท้าย → 2.0.0 Store, ห้ามมี 1.2.8
- เป้าหมาย: แก้โค้ดกว้างๆ (analyzers, fuzz, ความเร็ว, เทสต์ไม่เสถียร, accessibility) ให้ผู้ใช้จริงใช้ก่อน 1.2.7 ซึ่งจะหยุดแก้โค้ด
- ไม่อยู่ในรุ่นนี้ (ไป 1.2.7): ตรวจทุกฟังก์ชัน 3 ชั้น, ภาพหน้าจอใหม่ (รวม comment.jpg), เลขหน้าสารบัญคู่มือ, Sandbox/VM, Acrobat/Foxit/veraPDF, จองชื่อ Partner Center, อีเมล support

## สิ่งที่ตัดสินแล้ว
- ถอนการติดตั้ง: ก่อนลบข้อมูลผู้ใช้ต้องถามยืนยัน ค่าเริ่มต้น = เก็บไว้; รุ่น Store ถามตอนถอนไม่ได้ → เตือนในหน้าตั้งค่า + ปุ่มสำรอง
- หน้ารวมแอป `yrklab.com` หลังรุ่นเว็บ; อีเมล support ใน 1.2.7
- หน้าเว็บแบบ B ทำคู่ขนานใน session/worktree แยก (ไม่แตะโค้ดโปรแกรม) ปล่อยพร้อม 1.2.6

## หลักที่ใช้ทั้งรุ่น
- ไม่เพิ่มฟีเจอร์ ไม่เปลี่ยนหน้าตา (ยกเว้นปุ่มคัดลอกแจ้งปัญหา, ป้ายเตือนข้อมูลในรุ่น Store)
- ทุกขั้นต้องผ่านเทสต์ทั้งชุด; เทสต์ที่ต้องรันนาน (fuzz, ความเร็ว, ใช้งานนาน) ซ่อนหลัง env var แบบ `YRK_SCAN_BENCH`
- ส่วนความปลอดภัย (อัปเดต, เข้ารหัส, ปิดทับ, ลบไฟล์ผู้ใช้) Claude ตรวจ diff เองทุกครั้ง
- build เทสต์ OutDir ในโฟลเดอร์ repo (บทเรียน 1.2.5)

## ขั้น 0: บันทึกแผน (Claude)
- แทน `plan.md` ด้วยแผนนี้ แล้ว commit

## ขั้น 1: เทสต์ไม่เสถียร 4 ตัว — `gpt-6.1-sol` · medium
ทำก่อนเพื่อให้ผลเทสต์ของขั้นอื่นเชื่อถือได้
- `RecoveryStoreTests`: `[Collection(nameof(RecoveryStoreTests))]` ไม่มี definition และ `RecoveryStore.Folder` (static) ถูกสลับใน `App/CrashHandlerTests.cs` และ `App/SignatureOpacityTests.cs` ที่อยู่คนละ collection → race; แก้ให้ทั้งสามใช้ collection เดียวที่ `DisableParallelization` หรือให้ `RecoveryStore` รับโฟลเดอร์ผ่าน instance แทน static
- `ScanEpsonRegressionTests`: ใช้ `Dispatcher` + `DispatcherTimer` ขนานกับเทสต์ WPF → เข้า collection "WPF Application"
- `AppScanLayoutTests`: แทน `Thread.Sleep(10)` poll และ reflection `_cropScrollTimer` ด้วยการรอเงื่อนไขที่มีเวลาจำกัด
- `ProblemReportTests`: ไม่พึ่ง `Environment.UserName/MachineName` จริง (ฉีดค่า)
- **ทดสอบ:** รันทั้งชุด 10 รอบติด (สคริปต์วน) ต้องไม่ล้มเลย

## ขั้น 2: analyzers 234 ข้อ → 0 — แยก 2 ส่วน
- **2a กลไก** `gpt-6-luna` · low: CA1806 (64), CA1859 (33) และกลุ่มที่แก้ตรงตัว ไม่เปลี่ยนพฤติกรรม
- **2b ต้องคิด** `gpt-6.1-sol` · medium: CA2101 ใน `Pdf/Pdfium/PdfiumNative.cs` 5 จุด (กำหนด CharSet/marshalling ให้ถูก), MD5 `CosCrypt.cs` และ SHA1 `PdfSignatureVerifier.cs:1323` suppress เฉพาะจุดพร้อมเหตุผล (มาตรฐาน PDF), ข้อที่เหลือ
- **เหลือหลัง 2a (นับ unique, Opus 2026-11-24):** CA1822 19, CA5351 18, CA1068 12, CA1001 12, CA2201 10, CA1711 9, CA2012 7, CA2101 5, CA1838 4, CA5350 3, CA1720 3, CA1716 3, CA2208 2, CA1725 2; CA1861 ในเทสต์ปิดใน `Directory.Build.props` แล้ว (แบบ CA1707); CA1711/CA1720/CA1716 (ชื่อ) ถ้าเปลี่ยนชื่อแล้วกระทบ API/XAML มาก ให้ suppress พร้อมเหตุผลแทน
- ตรวจเพิ่มใน 2b: เทสต์ crop ของ `AppScanLayoutTests` ต้องรอปุ่ม Apply พร้อมเพราะเฟรม preview ซ้อน → ดูว่า `ScanDialog` (`_cropPreviewVersion` / `_previewVersion`) มีบั๊กจริงที่ผู้ใช้เจอได้ไหม
- หลังเป็น 0: ใส่ `WarningsAsErrors` เฉพาะกลุ่ม Security ใน `Directory.Build.props` กันข้อใหม่
- **ทดสอบ:** `dotnet build` 0 warning จาก analyzers, เทสต์ทั้งชุดผ่าน, Ken เปิด PDF/เซ็น/ปิดทับได้ปกติ; Claude ตรวจ 2b

## ขั้น 3: ชุด PDF ตัวอย่าง + ความเร็ว — `gpt-6.1-sol` · medium
- `tests/Corpus/` ไฟล์สร้างเอง (ต่อยอด `TestPdfFactory.cs`) + ไฟล์สาธารณะที่สัญญาอนุญาตชัด พร้อม `README` ระบุที่มา/สัญญา; ห้ามไฟล์ของ Ken
- ครอบ: สแกนเต็มหน้า, จาก Word, มีลายเซ็น, มีรหัสผ่าน, หน้าหมุน/ขนาดต่างกัน, ไทย, ฟอร์ม, 500 หน้า (สร้างตอนรัน ไม่ commit)
- เทสต์ round-trip: เปิด → บันทึก → เปิดใหม่ → เทียบจำนวนหน้า/ข้อความ (ฐานของชั้น 2 ใน 1.2.7)
- วัดความเร็ว (`YRK_PERF=1`): เปิด, render หน้าแรก, ค้นหา, บันทึก ต่อไฟล์ → เขียนผลเป็นไฟล์ไว้เทียบรุ่นถัดไป; จุดที่ช้าผิดปกติจดไว้ แก้เฉพาะที่ชัดเจน
- **ทดสอบ:** เทสต์ใหม่ผ่าน; ผลความเร็วรอบแรกจดใน PROJECT_NOTES

## ขั้น 4: fuzz test (SharpFuzz) แล้วแก้จุดแครช — `gpt-6.1-sol` · high
- โปรเจกต์ `tools/Fuzz/` (นอก solution) เป้าหมาย: `CosDocument.Load`, `PdfSignatureVerifier.Verify(byte[])`, `BackupReader.Inspect/Import`, `AppSettings.Load` + JSON loader อื่นใน `Services/` (stamps, digital-sign, etax, recent, bookmarks, positions, recovery), `SvgImport`
- seed จากขั้น 3; รันจำกัดเวลาต่อเป้าหมาย; PDFium (native) ไม่ fuzz ตรง พึ่ง `PdfResourceLimitTests`
- ทุก input ที่แครช → เทสต์ regression ใน `tests/` + แก้ให้ขึ้น error จาก `ErrorCatalog` แทนแครช
- **ทดสอบ:** รัน fuzz ครบทุกเป้าหมายไม่มีแครชใหม่, เทสต์ regression ผ่าน; Claude ตรวจส่วนลายเซ็นและ backup

## ขั้น 5: Stryker เฉพาะส่วนอัปเดต / เข้ารหัส / ปิดทับ — `gpt-6.1-sol` · medium
- `stryker-config.json` จำกัด mutate: `Security/UpdateSignature.cs`, `VerifiedUpdateSource.cs`, `Services/Backup/*` (เข้ารหัส), `CosCrypt.cs`, ส่วนปิดทับข้อมูลลับ
- เพิ่มเทสต์ฆ่า mutant ที่รอด; mutant ที่ฆ่าไม่ได้ (equivalent) จดเหตุผล
- **ทดสอบ:** คะแนน mutation ของไฟล์เหล่านี้ ≥ 80% (หรือจดเหตุผลรายจุด); Claude ตรวจ

## ขั้น 6: ปุ่มคัดลอกข้อมูลแจ้งปัญหาในหน้าต่างที่ยังไม่มี — `gpt-6.1-sol` · medium
- `DigitalSignDialog` (overload inline `ErrorText` บรรทัด ~354), `CreateDigitalIdDialog`, `ConvertScanDialog`, `ConvertScanResultDialog`
- ใช้ `Services/Errors/ProblemReport.Build` + `ReportRedactor` เดิม; error ของแปลงสแกนต้องมีรหัสจาก `ErrorCatalog` (ตอนนี้แสดงแค่ Message + NextStep)
- **ทดสอบ:** เทสต์ App ว่าปุ่มอยู่และข้อความที่คัดลอกไม่มี path/ชื่อผู้ใช้; th/en; สว่าง/มืด

## ขั้น 7: คีย์บอร์ด + AutomationProperties ทุกหน้าต่าง — `gpt-6.1-sol` · medium
- 13 หน้าต่างที่ยังไม่มีเลย (CertifiedCopy, Compress, Feedback, FileList, Message, Password, PrivacyPolicy, ScanCleanup, Shortcuts, SignAgain, Signature, Split, TrustCertificate) แล้วไล่ที่มีน้อย
- ปุ่มที่เป็นไอคอนต้องมี `AutomationProperties.Name` (แปล th/en), ช่องกรอกผูกกับป้าย, Tab order ถูก, Enter = ปุ่มหลัก, Esc = ปิด
- เทสต์กันถอย (แบบ `ColorUsageGuard`): ปุ่ม/ช่องที่ไม่มีข้อความต้องมีชื่อ
- **ทดสอบ:** เทสต์ guard ผ่าน; Ken ลอง Narrator 2–3 หน้าต่าง

### 10f: แก้หลังตรวจ 10e (Claude ตรวจ diff b3ac9fc) — `gpt-6.1-sol` · medium
1. **กลับไปใช้ตัวดาวน์โหลดของ Velopack** (`VerifiedUpdateSource.cs`): 10e เปลี่ยนไปใช้ HttpClient ของเราเองและเดา URL GitHub เอง = เปลี่ยนเส้นทางอัปเดตจริงเกินแผน เสี่ยงอัปเดตพังทั้งหมด
   - `DownloadReleaseEntry` เรียก `_inner.DownloadReleaseEntry` เสมอ; ลบ `_feedBase`, `DownloadPackageAsync`, `RequireDeclaredSize`, `CopyPackageAsync`
   - เก็บ: ตรวจขนาดใน manifest ก่อนดาวน์โหลด (`RequirePackageSize`) + ตรวจขนาดไฟล์หลังดาวน์โหลดใน `VerifySignatureAsync` (ต้องเท่ากับ manifest และไม่เกิน 512 MiB) แล้วลบไฟล์ที่ไม่ผ่าน (ทางเดิม)
   - ลบการเช็ก reparse point ใน `DeleteRejectedFile` และทางดาวน์โหลด (โปรไฟล์ที่อยู่บน junction/OneDrive จะอัปเดตไม่ได้หรือลบไฟล์ที่ไม่ผ่านไม่ได้)
   - เทสต์: แทนเทสต์ `CopyPackageAsync` ด้วย: inner เขียนไฟล์ยาวกว่า/สั้นกว่า manifest → ถูกปฏิเสธ + ไฟล์ถูกลบ + `SizeExceeded`; manifest > 512 MiB → ไม่เรียก inner เลย
2. **ไม่ลบไฟล์ที่บอกผู้ใช้ไว้** (`StaleFileCleanup.cs`, ข้อความ `FileSaveIncomplete`): เมื่อ rename ครั้งที่ 2 ล้ม ไฟล์ `~*.yrk-writing` คืองานของผู้ใช้ชิ้นเดียว แต่ตัวกวาดจะลบใน 1 วัน
   - ไฟล์ `~*.yrk-saving` / `~*.yrk-writing` ในโฟลเดอร์ผู้ใช้: ลบเฉพาะที่เก่ากว่า 14 วัน (staging ใน %TEMP% คง 1 วัน)
   - ข้อความ next step: "Your document is at: {0}. Rename it to .pdf or move it to keep it." + th
   - เทสต์: ไฟล์อายุ 2 วันในโฟลเดอร์ผู้ใช้ยังอยู่, 15 วันถูกลบ
- **ทดสอบ:** เทสต์อัปเดต/cleanup ทั้งหมดผ่าน + เทสต์ทั้งชุด; Ken ลองอัปเดตจริง 1 ครั้งก่อนปล่อย (ขั้น 12)

### 10g: แก้จากผลตรวจทั้งรุ่น (Codex read-only 2026-11-26, Claude ยืนยันในโค้ด ✔) — `gpt-6.1-sol` · high
1. ✔ **ข้อความ "เอกสารอยู่ที่: {0}" ขึ้น `{0}` ตรงตัว** (`Views/ErrorDialog.xaml.cs:18`): NextStep ไม่ได้ format args → ใช้ `Loc.F(error.NextStep, args)` เมื่อมี args (และใน `ProblemReport` ถ้าใช้ NextStep) + เทสต์ข้อความที่แสดงจริงมี path
2. ✔ **ไฟล์มีรหัสผ่าน: key ซ้ำในลายเซ็นไม่ถูกจับ** (`Security/CosCrypt.cs:~180`): ตอนถอดรหัสสร้าง `CosDictionary` ใหม่แต่ไม่คัด `HasDuplicateKeys` → คัดค่าต่อ (และทุกจุด clone dictionary); เทสต์ไฟล์เข้ารหัส + key ซ้ำ = Invalid
3. **XMP เทียบแบบ string** (`PdfSignatureVerifier.cs:~285/293`): ลำดับ attribute หรือ prefix namespace ต่างกันแต่ความหมายเดียวกัน → ขึ้นว่าแก้หลังเซ็น (ผู้ใช้เห็นผิด) → เทียบเชิงความหมาย (ชื่อเต็ม namespace + ค่า, ไม่สนลำดับ attribute/prefix) และยกเว้นเฉพาะ property ที่ระบุ namespace ด้วย (xmp:ModifyDate, xmp:MetadataDate, xmpMM:InstanceID, xmpMM:History, pdf:Producer, x:xmptk) ไม่ใช่ LocalName อย่างเดียว; เทสต์: สลับลำดับ attribute/เปลี่ยน prefix = ไม่ถูกแก้, เปลี่ยน dc:title = ถูกแก้, Producer ใน namespace อื่นเปลี่ยน = ถูกแก้
4. **ปิดทับ: ฟอนต์ Type 3 อ้าง Form ต้นฉบับผ่าน /Resources ของฟอนต์** (`PdfRedactor.cs:~638/701`): หลังตัด ถ้า object ต้นฉบับที่ถูกแทนยังเข้าถึงได้จาก /Font (Type 3 /Resources) ของหน้าที่ปิดทับ ให้ตัดออกถ้าไม่ได้ใช้จริง ถ้าพิสูจน์ไม่ได้ให้ fail closed; เทสต์ไฟล์ Type 3 + Form ลับ; corpus ปิดทับยังผ่านทุกไฟล์
5. ✔ **ตัวกวาดตรวจชื่อหลวมไป** (`StaleFileCleanup.cs:49/54`): ต้องตรงรูปแบบที่แอปสร้างเท่านั้น: โฟลเดอร์ `yrk-backup-` + GUID 32 hex พอดี; ไฟล์ `~{ชื่อ}.{GUID 32 hex}.yrk-saving|yrk-writing`; เทสต์ `yrk-backup-manual` และ `~a.yrk-writing` (ไม่มี GUID) ไม่ถูกลบ
6. ✔ **ข้อความ "เปิด {0} ไฟล์ในแท็บ?" ค้างภาษาแรก** (`MainViewModel.Tabs.cs:15` static CompositeFormat) → แปลตอนแสดง; เทสต์สลับภาษา
- รับไว้: `/Cont#65nts` หรือ comment ระหว่าง /Contents กับค่า (ไม่พบในโปรแกรมจริง ผลคือขึ้น Invalid ไม่ใช่ Valid ผิด); `.bad` ที่ผู้ใช้ตั้งชื่อเลียนแบบ `.bad1` เอง
- **ทดสอบ:** เทสต์ใหม่ล้มก่อนแก้ทุกข้อ + เทสต์ทั้งชุด; Claude ตรวจ diff ข้อ 2–5

### 7b: แถบด้านซ้าย ซ่อน/เปิดง่ายขึ้น (Ken 2026-11-26) — `gpt-6.1-sol` · medium
มีปุ่มอยู่แล้ว (`MainWindow.xaml:366`, เมนูมุมมอง) แต่ไม่มีปุ่มลัดและอาจไม่จำสถานะ; ไม่เปลี่ยนหน้าตา
- ปุ่มลัด **F4** สลับแถบ (เหมือน Acrobat; ตอนนี้ F4 ยังไม่ถูกใช้); tooltip ปุ่ม/เมนูแสดง "(F4)"; เพิ่มในหน้าต่าง Shortcuts (th/en)
- จำสถานะเปิด/ปิดใน settings: เปิดไฟล์ใหม่ แท็บใหม่ และเปิดโปรแกรมใหม่ ใช้ค่าที่ผู้ใช้เลือกล่าสุด
- จุดที่สั่งเปิดแถบเอง (`MainWindow.xaml.cs:330`, `:1136`, `MainWindow.Home.cs:534`): ตรวจว่าแต่ละจุดเกิดจากอะไร ให้เปิดเองได้เฉพาะเมื่อผู้ใช้กดสิ่งที่ต้องใช้แผงนั้นโดยตรง (เช่น กดดูความคิดเห็น/ที่คั่น) ไม่ใช่ตอนเปิดไฟล์ และไม่บันทึกทับค่าที่ผู้ใช้เลือก
- ไม่ทำ: ซ่อนอัตโนมัติตามขนาดหน้าต่าง (เลื่อนไปหลัง 2.0.0)
- **ทดสอบ:** เทสต์ App: F4 สลับได้, ปิดแล้วเปิดไฟล์/แท็บใหม่ยังปิด, ค่าคงอยู่หลังโหลด settings ใหม่; settings เก่าที่ไม่มีค่านี้ = เปิด (เหมือนเดิม)

## ขั้น 8: ข้อมูลผู้ใช้ตอนถอนการติดตั้ง — Claude ออกแบบ + `gpt-6.1-sol` · high (ลบไฟล์ผู้ใช้ → Claude ตรวจ)
- ตอนนี้ `Program.cs` hook `OnBeforeUninstallFastCallback` ถอนแค่ file association ข้อมูลใน `%LOCALAPPDATA%\YRK\EasyPdf\` จึงค้างไว้อยู่แล้ว (= "เก็บไว้")
- Claude ตรวจก่อนว่า fast callback ของ Velopack แสดงหน้าต่างถามได้ไหม (มีเวลาจำกัด)
  - ได้: ถาม "ลบตรายาง/Digital ID ด้วยไหม" ค่าเริ่มต้น = ไม่ลบ
  - ไม่ได้: คงเก็บไว้ + เพิ่มปุ่ม "ลบข้อมูลทั้งหมดของฉัน" ในหน้าตั้งค่า (ถามยืนยัน + เสนอสำรองก่อน) + คู่มือบอกที่อยู่โฟลเดอร์
- **ผลตรวจ (Claude 2026-11-26):** เอกสาร Velopack: uninstall hook มีเวลา 30 วินาที และ "may not show any UI" ยกเลิกการถอนไม่ได้ → ถามตอนถอนไม่ได้; ตัวถอนลบแค่ `%LOCALAPPDATA%\{packId}` ข้อมูลใน `YRK\EasyPdf` จึงอยู่ต่อ (= เก็บไว้ ตรงกับที่ตัดสิน)
  - มีอยู่แล้วในหน้าต่าง "ความเป็นส่วนตัวและความปลอดภัย": ข้อความ "ถอนแล้วไม่ลบโฟลเดอร์ข้อมูล", ปุ่มเปิดโฟลเดอร์ข้อมูล, ปุ่มสำรอง/นำเข้า
  - Digital ID ใน Windows certificate store ไม่ใช่ของแอป ห้ามลบ; ไฟล์ .pfx อยู่ใน `DigitalIDs\`
  - **Ken เลือก (ก) 2026-11-26:** ไม่เพิ่มปุ่มลบ; เพิ่มย่อหน้า "ถอนการติดตั้ง" ในคู่มือ `docs/guide/th.html`/`en.html` (หัวข้อสำรองข้อมูล) แล้ว; คู่มือ PDF build ใหม่ตอนขั้น 12; ส่วนรุ่น Store รอผลขั้น 11
  - ทางเลือกเดิม: (ก) พอแค่นี้ + คู่มือบอกที่อยู่โฟลเดอร์ (ไม่เพิ่มปุ่มลบ, ตามหลัก "ไม่เพิ่มฟีเจอร์") หรือ (ข) เพิ่มปุ่ม "ลบข้อมูลทั้งหมดของฉัน" (ยืนยัน + เสนอสำรองก่อน + ลบเฉพาะรายชื่อไฟล์/โฟลเดอร์ของแอป + รีสตาร์ต)
- รุ่น Store (`YRK_STORE`): ข้อความเตือนในหน้าตั้งค่าว่าถอนแอปแล้วข้อมูลหาย + ปุ่มสำรอง `.yrkbackup`
- **ทดสอบ:** ติดตั้ง/ถอนจริงบนเครื่อง Ken ทั้งสองทาง (`make-test-msix.ps1`), ไม่มีไฟล์ขยะในโฟลเดอร์ติดตั้ง

## ขั้น 9: ใช้งานนาน (หน่วยความจำ / GDI) — `gpt-6.1-sol` · medium
- เทสต์ `YRK_SOAK=1`: เปิด/ปิด 50 ครั้ง, ไฟล์ 500 หน้าเลื่อนทั้งเล่ม, เปิดหลายแท็บ; วัด private bytes + `GetGuiResources` (GDI/USER) ก่อน/หลัง
- จุดที่บวมเรื่อยๆ → หาสาเหตุและแก้ (ถ้าเกิน 30 บรรทัดหรือหลายไฟล์ แยกเป็นขั้นย่อย)
- **ทดสอบ:** handle และหน่วยความจำกลับมาใกล้ค่าเริ่มต้นหลัง GC; Ken เปิดทิ้งไว้หลายชั่วโมง 1 รอบ

## ขั้น 9b: ไฟล์ 500 หน้าไม่คืนหน่วยความจำหลังปิด — `gpt-6.1-sol` · high (หาสาเหตุก่อน)
- ผลขั้น 9: private ~260 → ~970 MiB ตอนเลื่อนไฟล์ 500 หน้า และค้างอยู่หลังปิดแท็บ; managed heap ลดลงแล้ว (76 → 57 MiB) จึงน่าจะเป็น native (PDFium document/page/bitmap ที่ยังไม่ปิด, แคชภาพหน้า, WriteableBitmap/BitmapSource ที่ยังมีคนถือ) หรือ visual tree ของทุกหน้าที่ไม่ virtualize
- 9b-1 หาสาเหตุ: วัดแยกส่วน (นับ handle PDFium ที่เปิดค้าง, ขนาดแคชภาพ, จำนวน visual หน้า, `GC.GetGCMemoryInfo`, native heap) บน `SoakTests` แล้วระบุจุดที่ถือหน่วยความจำไว้ พร้อมหลักฐาน **ห้ามแก้ก่อนรายงาน**
- **ผล 9b-1 (วัดแล้ว; เครื่องมือ: `tests/Yrk.PdfStudio.Core.Tests/App/SoakDiagnosisTests.cs`, รัน `YRK_SOAK_DIAG=1`, รายงานดิบ `tests/Soak/results/diag-*.txt`)**
  - **PDFium ไม่ใช่สาเหตุ:** โหมด render-only (ไม่มี UI) ไล่ 500 หน้า private 145 → peak 241 → 135 MiB หลังปิด; document ที่เปิดค้าง 1 → 0, page cache 8 หน้าถูกเก็บกวาด; bitmap ที่เรนเดอร์ 12 ใบคืน native heap ~108 MiB เมื่อเคลียร์ภาพ (BitmapFactory ไม่รั่ว); ภาพหน้าเต็มถูกปล่อยถูกต้อง (เหลือ 5 ภาพ = 21 MiB ท้ายการเลื่อน)
  - **สาเหตุ 1 (ใหญ่สุด) รายการหน้าหลักไม่ virtualize:** `PageScroller` สร้างครบ 500 container × 53 visual = 26,526 visual, 1,500 `Image`; แค่เปิดไฟล์ (ยังไม่เลื่อน) private 135 → 352 MiB (+217), managed live 39 → 183 MiB (+144, ตกหน้าละ ~290 KB), Win32 heap +32 MiB. ปิดแล้ว managed live กลับ 45 MiB (คือไม่รั่วแต่แพงมาก)
  - **สาเหตุ 2 GC กันเนื้อที่ไว้ (ไม่ใช่วัตถุที่ถูกอ้าง):** ตอนเลื่อน GC committed ~342 MiB ทั้งที่ live ~184; ปิดแท็บแล้ว committed ยัง 190–270 MiB ขณะ live 45 MiB (byte[] พิกเซลหน้า ~4 MB ต่อใบอยู่ LOH แล้วแตกเป็นช่อง); `GC.Collect` แบบ aggressive + LOH compaction ลด committed 190 → 45 และ private 548 → 337 MiB ทันที ส่วน working-set trim / HeapCompact / pump render thread ไม่ช่วย private (ลดแค่ WS)
  - **สาเหตุ 3 thumbnail ค้าง 500 ใบ (54 MiB, native):** ท้ายการเลื่อน `Thumbnail` ไม่ null ครบ 500 หน้า แม้ ThumbnailList realize แค่ 5 container (`ReleaseThumbnail` ที่ MainWindow.xaml.cs:714 ไม่ถูกเรียกครบเมื่อเลื่อนข้ามเร็ว) ปิดแล้วหายไปพร้อม `Pages`
  - **ที่ยังอธิบายไม่ได้:** หลังปิดหน้าต่างและบีบทุกอย่างแล้ว private ยังสูงกว่า baseline ~155–200 MiB (VirtualQuery private นอก GC และ Win32 heap) น่าจะเป็นแคชของ WPF/WIC ที่เทสต์ไม่มีตัวนับ ไม่มีหลักฐานว่าเป็นของแอป; แก้ข้อ 1–3 แล้วค่อยวัดซ้ำ ค่า assert baseline+150 MiB อาจต้องปรับตามจริง
  - **วิธีแก้ที่เสนอ:**
    1. (เล็ก ผลเร็ว) หลังปิดเอกสารใหญ่ (หน้า > ~50) ตั้ง `GCSettings.LargeObjectHeapCompactionMode = CompactOnce` + `GC.Collect(2, GCCollectionMode.Forced, true, true)` และเคลียร์ `Image`/`Thumbnail` ของทุกหน้าก่อนปล่อย `Pages` — `MainViewModel.cs` (`ReleaseDocumentAsync`) ~10 บรรทัด; ไม่กระทบความเร็วเลื่อน
    2. (เล็ก) ให้ thumbnail นอกช่วงมองเห็น ±N ถูกล้างเมื่อ ThumbnailList เลื่อน — `MainWindow.xaml.cs` + `MainViewModel.cs` ~15–25 บรรทัด
    3. (เล็ก) ลด LOH: `GCConserveMemory` ใน runtimeconfig (csproj) ~1–3 บรรทัด ต้องวัด `YRK_PERF`
    4. (ผลมากสุด แต่ใหญ่) **ต้อง virtualize หรืออย่างน้อยลดจำนวน visual ต่อหน้า** (53 → ไม่กี่ตัว สร้าง overlay แบบ lazy เมื่อหน้าอยู่ในช่วงมองเห็นหรือมีของให้แสดง) — `MainWindow.xaml` (template ของ `PageScroller`) + `MainWindow.xaml.cs` ~80–200 บรรทัด หลายไฟล์ เสี่ยง (ตำแหน่งเลื่อน, กระโดดหน้า, ไฮไลต์ค้นหา, ฟอร์ม, คีย์บอร์ด/Narrator); **ให้ Claude ตัดสินใจก่อนส่ง Codex**; ทางเบากว่า: คงโครง 500 container แต่สร้าง overlay เมื่อหน้าเข้าช่วงมองเห็น
- 9b-2 แก้: ปิด/คืนทรัพยากรตอนปิดแท็บ และ/หรือจำกัดแคชภาพหน้า; ถ้าต้อง virtualize รายการหน้า (หลายไฟล์) ให้ Claude ตัดสินใจก่อน; ห้ามเปลี่ยนหน้าตาหรือความเร็วเลื่อน/เปิดที่วัดไว้ในขั้น 3
- **ทดสอบ:** `YRK_SOAK=1` หลังปิดไฟล์ 500 หน้า private กลับมาไม่เกิน baseline + 150 MiB (เพิ่ม assert), GDI/USER นิ่งเหมือนเดิม, เทสต์ทั้งชุดผ่าน, `YRK_PERF=1` ไม่ช้ากว่าเดิมเกิน 20%

### 9b-2 ตัดสินใจ (Claude, 2026-11-26)
- ทำใน 1.2.6: ข้อ 1 (บีบ LOH + ล้าง Image/Thumbnail ตอนปิดเอกสาร), ข้อ 2 (ปล่อย thumbnail นอกช่วงที่เห็น), ข้อ 3 (GCConserveMemory ถ้า `YRK_PERF=1` ไม่ช้าลงเกิน 20%)
- ไม่ทำใน 1.2.6: virtualize รายการหน้า และแบบสร้าง overlay เฉพาะหน้าใกล้จอ (เสี่ยงกับตำแหน่งเลื่อน, ค้นหา, ฟอร์ม, Narrator ในรุ่น hardening) → จดเป็นงานหลัง 2.0.0 ถ้าผู้ใช้เจอไฟล์ใหญ่ช้า
- assert: วัดใหม่หลังแก้ แล้วตั้งเกณฑ์จากค่าจริง + เผื่อ 100 MiB (ไม่ใช้ baseline + 150 ถ้าเกินเพราะ visual tree)

## ขั้น 10: ตรวจความปลอดภัยชั้น 3 — Claude + Codex read-only
- ทีละส่วน: อัปเดต, ไฟล์สำรองเข้ารหัส, ปิดทับ (ข้อความใต้กล่องหายจริง), ไฟล์มีรหัสผ่าน, ลายเซ็น/LTV/CRL (รวม SHA1), ลบ/เขียนทับไฟล์ (race ตอนบันทึกทับที่ค้างจาก 1.2.4), ไฟล์ temp, `settings.json.bad` ที่ค้างจาก 1.2.5
- จุดที่เจอ: เล็กแก้เอง ใหญ่ส่ง `gpt-6.1-sol` · high
- **ทดสอบ:** รายการผลตรวจต่อส่วนใน PROJECT_NOTES, ทุกข้อแก้หรือมีเหตุผลรับไว้

## ขั้น 10 ผลตรวจ (Codex read-only gpt-6.1-sol high, 2026-11-26; Claude ยืนยันในโค้ดแล้วเฉพาะข้อ ✔)
แก้เป็นขั้นย่อย ทุกขั้นต้องมีเทสต์ regression ที่ล้มก่อนแก้ และ Claude ตรวจ diff เอง

### 10a: เปลี่ยนรหัสผ่านแล้วงานที่ยังไม่บันทึกหาย — `gpt-6.1-sol` · high
- ✔ `MainViewModel.Security.cs:60` และ `:100` เรียก `doc.SaveDecryptedAsync()` จากเอกสาร native ซึ่งไม่มีข้อความที่วาง / แก้ข้อความ / ช่องฟอร์มใหม่ ที่ `TransformToFileAsync` ใส่ไว้ใน `input` (Transforms.cs:81) → ไฟล์ที่มีรหัสผ่าน + แก้ค้าง แล้วกดใส่/ถอดรหัสผ่าน = งานหาย
- แก้: ถอดรหัสจาก `input` (bytes ที่เตรียมแล้ว) ไม่ใช่จาก native doc
- เพิ่ม: เทียบรหัสผ่าน owner/user หลัง normalize (FormKC) + ตัด 127 bytes แล้ว ถ้าเท่ากันให้ปฏิเสธ (`ProtectDialog.xaml.cs:63`, `PdfSecurity.cs:167`); รหัสยาวเกิน 127 bytes (ไทยถึงเร็ว) ต้องเตือน
- **ทดสอบ:** ไฟล์มีรหัสผ่าน + วางข้อความ → ถอด/ใส่รหัส → ข้อความยังอยู่; รหัสไทยยาว

### 10b: ปิดทับข้อมูลลับ ยังเหลือข้อมูลเดิมในไฟล์ — `gpt-6.1-sol` · high
- ✔ `PdfRedactor.cs:399/430` ล้าง `/V` `/DV` ของ field แม่ แต่ไม่ล้าง `/RV` (rich text value)
- ✔ `PruneUnusedXObjects` (`PdfRedactor.cs:682`) ตัดเฉพาะหน้าที่ปิดทับ → ถ้าหลายหน้าใช้ /Resources ร่วมกัน (พบบ่อยในไฟล์จาก Word/สแกนเนอร์) Form XObject ต้นฉบับยังถูกอ้างจากหน้าอื่นที่ไม่ได้วาดมัน จึงอยู่ในไฟล์ต่อ; `VerifyImages` ยกเว้นภาพที่หน้าอื่นอ้างได้ โดยไม่ดูว่าวาดจริง
- แก้: ตัด resource ที่ไม่ได้ใช้จริงทุกหน้าที่อ้าง object ต้นฉบับ (ไม่ใช่แค่หน้าที่ปิดทับ); ถ้าพิสูจน์ไม่ได้ให้ fail closed; ล้าง `/RV` ทั้งสายแม่
- **ทดสอบ:** ไฟล์ 2 หน้าใช้ /Resources ร่วม, Form XObject มีข้อความลับวาดหน้า 1 เท่านั้น → ปิดทับหน้า 1 → ไม่มีข้อความนั้นในไฟล์ผลลัพธ์ (ค้นทั้ง stream ที่ถอด filter แล้ว); ฟอร์ม rich text + parent ร่วม

### 10c: ตรวจลายเซ็น — `gpt-6.1-sol` · high
- ✔ `TryByteRange` (`PdfSignatureVerifier.cs:272`) เช็กแค่ `<` ตัวแรกกับ `>` ตัวท้ายของช่องว่าง ไม่เช็กว่าข้างในเป็น hex ล้วน และไม่เช็กว่าตรงกับตำแหน่ง token `/Contents` จริง → ข้อมูลใน dictionary ลายเซ็นที่อยู่นอกส่วนที่เซ็นถูกแก้ได้แต่ยังขึ้น Valid
- แก้: ช่องว่างต้องเป็น hex/whitespace ล้วน และต้องเป็นค่าของ `/Contents` ของ dictionary นี้พอดี; key ซ้ำใน signature dictionary = Invalid
- (ยังไม่ยืนยัน) ลายเซ็นที่เพิ่มทีหลังได้รับยกเว้นว่า "เป็นแค่การเซ็น" โดยไม่ตรวจว่าลายเซ็นนั้นถูกต้องจริง (`:646`, `:792`) → ต้องตรวจ cryptographic ก่อนยกเว้น ไม่งั้นนับเป็นการแก้ไข
- (ยังไม่ยืนยัน) XMP ที่เปลี่ยนหลังเซ็นถูกยกเว้นทั้งก้อน (`:589`, `:1041`) → ยกเว้นเฉพาะที่เกี่ยวกับการเซ็น
- **ทดสอบ:** ไฟล์ที่ใส่ข้อมูลใน padding ของ /Contents → Invalid; widget ลายเซ็นปลอมทีหลัง → ModifiedAfterSigning

### 10d: แสดงผลเมื่อตรวจลายเซ็นไม่ครบ — รอ Ken ตัดสินใจ (เปลี่ยนหน้าตา)
- ออฟไลน์/ตรวจ revocation ไม่ได้ ยังขึ้นเขียว Valid; ไม่อ่าน OCSP ที่ฝังใน DSS; SHA-1 ไม่มีป้ายเตือน
- ข้อเสนอ: สถานะ "ถูกต้อง แต่ยังตรวจการเพิกถอนไม่ได้" (สีเหลือง) + ป้าย "อัลกอริทึมเก่า (SHA-1)"; อ่าน OCSP จาก DSS — ทำใน 1.2.6 หรือ 1.2.7

### 10d ตัดสินใจ (Ken 2026-11-26: ใช้สีเหลือง) — `gpt-6.1-sol` · high
- สถานะใหม่ "ถูกต้อง แต่ยังตรวจการเพิกถอนไม่ได้" (สีเหลือง ใช้ WarningBrush เดิม) เมื่อ cryptographic ผ่าน + ใบรับรองเชื่อถือได้ แต่ revocation = offline/unknown
- ป้ายเตือน "อัลกอริทึมเก่า (SHA-1)" เมื่อ digest ของลายเซ็นหรือ CRL เป็น SHA-1 (ยังไม่เปลี่ยนเป็น Invalid)
- อ่าน OCSP ที่ฝังใน DSS (`/OCSPs`, VRI `/OCSP`) ก่อนไป network; ผ่าน = RevocationChecked
- ทุกจุดที่แสดงสถานะ: แถบลายเซ็น, หน้าต่างรายละเอียด, รายงานตรวจ; ข้อความ th/en; เทสต์ App สว่าง/มืด
- ห้ามทำให้ลายเซ็นที่ตรวจครบแล้วเปลี่ยนสถานะ

### 10e: เก็บกวาด — `gpt-6.1-sol` · medium
- อัปเดต: จำกัดขนาดแพ็กเกจ (ขนาดที่ประกาศ + นับ byte ระหว่างดาวน์โหลด) `VerifiedUpdateSource.cs:69/154`
- `settings.json.bad`: ลองซ้ำได้ (ไม่ล้มถ้ามี .bad อยู่แล้ว เก็บไม่เกิน 3 ชุด) `AppUpdater.cs:350/365`
- temp: `%TEMP%\yrk-backup-*` และไฟล์ `.yrk-saving` / `.yrk-writing` ที่ค้างจากแครช ให้ถูกกวาดตอนเริ่มโปรแกรม
- บันทึกทับ: ตรวจผล reopen (`Transforms.cs` / `Editing.cs:908`) ถ้า rename ครั้งที่ 2 ล้มต้องบอกผู้ใช้ว่าไฟล์อยู่ที่ไหน ไม่ใช่ขึ้นว่าบันทึกสำเร็จ

### รับไว้ / เลื่อน (จดเหตุผล)
- ช่วงเวลาระหว่างตรวจลายเซ็นแพ็กเกจกับ apply (ต้องมีสิทธิ์เขียนโฟลเดอร์ผู้ใช้อยู่แล้ว) → รับไว้
- import backup ล้มกลางทางไม่ rollback อัตโนมัติ (มี safety backup ให้กู้เอง) → 1.2.7
- คัดลอกหน้าจากไฟล์มีรหัสผ่าน เขียน PDF ไม่เข้ารหัสลง %TEMP% ชั่วคราว → 1.2.7 (ลบเมื่อปิดปกติ)
- รหัสผ่านค้างในหน่วยความจำ (string) → รับไว้ (ต้องเข้าถึง memory ของ process)

## ขั้น 11: ศึกษาติดตั้งสองช่องทาง + กุญแจ — Claude (ไม่แก้โค้ด)
- ลองด้วย `make-test-msix.ps1`: MSIX (runFullTrust) อ่าน `%LOCALAPPDATA%\YRK\EasyPdf\` ของรุ่น GitHub ได้จริงไหม (ดู redirect ที่ `PackageIdentity.cs:84`)
- อ่าน Store Policies ฉบับ 2026-10-22 ส่วนที่เกี่ยว แล้วอัปเดต `docs/microsoft-store-research.md`; ผลใช้ออกแบบการย้ายข้อมูลใน 1.2.7/2.0.0
- กุญแจเซ็นอัปเดต: Ken ยืนยันว่ามีสำเนาเข้ารหัสนอกเครื่อง แล้วจดแค่ "มีแล้ว"

## ขั้น 11b: สแกนจากถาดป้อนกระดาษ (Ken 2026-11-27) — `gpt-6.1-sol` · high
อาการ (Epson L6270, ถาดป้อนกระดาษ): สแกนได้ทีละหน้า ต้องกดสแกนใหม่ทุกหน้า และข้อความว่างกลางจอบอก "วางเอกสารบนกระจก" แม้เลือกถาดป้อน
หลักฐาน: log 2026-11-27 09:11 และ 2026-11-24 มี YRK-SCN-002 (0x80210006 WIA device busy); ลูปใน `WiaScannerService.ScanAsync` จับแค่ 0x80210003 (ถาดว่าง) ส่วน busy ระหว่างหน้าทำให้หยุดทั้งงาน
1. `Scanning/WiaScannerService.cs`: เมื่อ source เป็น Feeder/Duplex และ**ได้หน้าแล้วอย่างน้อย 1 หน้า** ถ้า `Transfer` ล้มด้วย 0x80210006 (busy) หรือ 0x80210007 (warming up) ให้รอแล้วลองใหม่ (เริ่ม 300 ms เพิ่มขึ้นทีละเท่า สูงสุดรวม ~15 วินาที) ตรวจ cancellation ระหว่างรอ; ครบเวลาแล้วยังไม่ว่าง → โยน error เดิม (หน้าที่ได้แล้วยังเก็บไว้ เพราะ ViewModel เพิ่มทีละหน้าอยู่แล้ว); แยกตรรกะ retry เป็นเมธอด `internal static` ที่ทดสอบได้โดยไม่ต้องมีเครื่องสแกน (ส่ง delay/func เข้าไป); flatbed และหน้าแรกไม่ retry (คงพฤติกรรมเดิม)
2. `Views/ScanDialog.xaml.cs` (+ `.xaml` ถ้าจำเป็น): ข้อความ `EmptyHint` เปลี่ยนตามแหล่งกระดาษที่เลือก: Flatbed = ข้อความเดิม; Feeder/Duplex = "Put the pages in the document feeder, then press Scan. All pages are scanned in one go." อัปเดตตอน `OnSourceChanged` และตอนเปิดหน้าต่าง
3. `Localization/th.json`: "ใส่เอกสารในถาดป้อนกระดาษ แล้วกด สแกน ระบบจะสแกนทุกแผ่นต่อเนื่องจนหมด"
- **ทดสอบ:** เทสต์หน่วยของ retry (busy 2 ครั้งแล้วสำเร็จ = ได้ครบ, busy เกินเวลา = โยน error, หน้าแรก busy = ไม่ retry, ยกเลิกระหว่างรอ = หยุด), เทสต์คีย์แปลผ่าน, build analyzers 0; Ken ลองจริงกับ L6270 ใส่ 3–5 แผ่น
- ถ้า Ken ลองแล้วยังหยุดทีละหน้าโดยไม่มีข้อความ error → ต้องเก็บ log ต่อ (อาจเป็น driver ส่งแค่ 1 หน้าต่อ Transfer แล้วตอบถาดว่าง)
- **ผลลองจริง (Claude 2026-11-27, สคริปต์ทดสอบกับ L6270):** สาเหตุจริงไม่ใช่ busy: WIA Automation รับ Pages (3096) ได้แค่ 1 (ค่าอื่น Transfer ตอบ 0x80070057) และเมื่อ Pages=1 Epson สแกน 1 แผ่นแล้ว**ดันแผ่นที่เหลือออก** (busy ~48 วิ แล้วตอบถาดว่าง); รอ/ต่อใหม่ทุกหน้าไม่ช่วย; `Windows.Devices.Scanners` (`ScanFilesToFolderAsync`, Feeder, `MaxNumberOfPages=0`) สแกนครบ 5/5 แผ่นใน 67 วิ → ข้อ 1 (retry) เก็บไว้เป็นกันพลาดของ driver อื่น ส่วนการแก้จริงอยู่ขั้น 11c

## ขั้น 11c: ถาดป้อน/สองหน้า ใช้ Windows.Devices.Scanners (Ken เลือก 2026-11-27) — `gpt-6.1-sol` · high
หลัก: flatbed, ดูตัวอย่าง (preview), ค้นหาเครื่อง ใช้ WIA เหมือนเดิม; **เฉพาะ Feeder/Duplex** ใช้ WinRT ImageScanner; หาเครื่อง WinRT ไม่เจอหรือไม่รองรับ Feeder → ใช้ทาง WIA เดิม + notice
1. `Yrk.PdfStudio.App.csproj` (และโปรเจกต์เทสต์ที่อ้าง App): `TargetFramework` → `net10.0-windows10.0.19041.0`, คง `SupportedOSPlatformVersion` ให้ Windows 10 1809+ ยังติดตั้งได้; จด**ขนาด publish ก่อน/หลัง** (MB) ในสรุป; analyzers ต้อง 0
2. ไฟล์ใหม่ `Scanning/WinRtFeederScanner.cs` (internal) เรียกจาก `WiaScannerService.ScanAsync` เมื่อ source เป็น Feeder/Duplex:
   - **จับคู่เครื่อง:** ชื่อใน WIA กับ WinRT ต่างกันได้ (เครื่อง Ken: WIA "EPSONA6260B (L6270 Series)", WinRT "Epson การตลาด") → จับคู่ด้วย id ไม่ใช่ชื่อ: WIA DeviceInfo property **"PnP ID String"** (`WIA_DIP_PNP_ID`) **เท่ากับ** WinRT `DeviceInformation.Id` แบบไม่สนตัวพิมพ์ (ตรวจแล้ว 2026-11-27 ทั้ง 2 เครื่อง: Epson WSD `\\?\swd#dafwsdprovider#urn:uuid:…#{6bdd1fc6-…}`, Toshiba e-STUDIO2510AC eSCL `\\?\swd#escl#fdf20080-…#{6bdd1fc6-…}`); จับไม่ได้ → fallback WIA (ห้ามเดาเครื่องเดียว เพราะเครื่อง Ken มี 2 เครื่องแล้ว); ใช้ `FromIdAsync(id)` ตรงๆ ไม่ต้องเรียก FindAll
   - ความสามารถจริง: Epson feeder ✔ duplex ✘; Toshiba feeder ✔ duplex ✔
   - **ตั้งค่า:** `FeederConfiguration.MaxNumberOfPages = 0`, `Duplex = true` เมื่อเลือก Duplex (ถ้า `CanScanDuplex` เป็น false → notice แล้วสแกนหน้าเดียว), ColorMode → `ImageScannerColorMode` (ไม่รองรับ → ใกล้สุด + notice แบบเดิม), DPI → `DesiredResolution` แล้วใช้ `ActualResolution` เป็น dpiX/dpiY, รูปแบบไฟล์ใช้ Bitmap/PNG ที่ `IsFormatSupported`, พื้นที่ (Region) ตัดในซอฟต์แวร์ด้วย `ScanRegion.Crop` เหมือนทาง fallback
   - **ไฟล์ชั่วคราว:** สแกนลงโฟลเดอร์ใหม่ชื่อสุ่มใต้ temp ของแอปที่มีอยู่ (ใช้ helper/ที่เดิมที่ตัวกวาดรู้จัก ห้ามคิดที่ใหม่เอง) อ่านเรียงตามลำดับหน้า ส่ง `progress.Report` ทีละหน้า แล้ว**ลบไฟล์และโฟลเดอร์ใน finally** ทุกกรณี (สำเร็จ/ล้ม/ยกเลิก) — Claude ตรวจทุกบรรทัด
   - **ยกเลิก:** `CancellationToken` → `Cancel()` ของ async operation; หน้าที่ได้แล้วยังส่งให้ ViewModel ตามพฤติกรรมเดิม
   - **error:** HRESULT ผ่าน `MapError` เดิม (0x80210003 ตอนเริ่ม = ถาดว่างเหมือนเดิม, กระดาษติด/ไม่ว่าง = รหัสเดิม) ห้ามเพิ่มรหัส error ใหม่
   - รันบน thread ที่เหมาะกับ WinRT (ไม่ต้องอยู่ใน `ScannerSta` ถ้าไม่จำเป็น) และไม่ค้าง UI
3. แยกส่วนที่ไม่ต้องมีเครื่องเป็นฟังก์ชัน `internal static` ทดสอบได้: จับคู่เครื่อง, แปลงสี/DPI/notice, เรียงไฟล์ตามหน้า
- **ไฟล์ที่แก้ได้:** csproj ทั้งสอง, `Scanning/WiaScannerService.cs`, `Scanning/WinRtFeederScanner.cs` (ใหม่), `Localization/th.json` (ถ้ามี notice ใหม่), เทสต์ใน `tests/Yrk.PdfStudio.Core.Tests`
- **ทดสอบ:** เทสต์หน่วยของข้อ 3, เทสต์เดิมทั้งชุดผ่าน, build Release analyzers 0; Claude ลองกับ L6270 (5 แผ่น ถาดป้อน) ผ่านแอปจริง; Ken ลองสแกน 2 หน้า/สีเทา/ยกเลิกกลางทาง

ผลขั้น 11c (2026-11-27):
- [x] ข้อ 1–3: เปลี่ยน App/Tests เป็น `net10.0-windows10.0.19041.0`, กำหนด `SupportedOSPlatformVersion=10.0.17763.0`; Feeder/Duplex ใช้ WinRT และ fallback WIA พร้อม notice; ไม่เปลี่ยนเนื้อหา flatbed/preview/ค้นหาเครื่องของ WIA หรือ MapError/ข้อความ error เดิม
- [x] จับคู่ด้วย WIA DeviceInfo property 16 (PnP ID String) → `FromIdAsync` และตรวจ `ImageScanner.DeviceId` แบบ `OrdinalIgnoreCase`; อ่าน property จริงยืนยันตรงทั้ง Epson และ Toshiba โดยไม่เรียกสแกน (Epson feeder=true/duplex=false, Toshiba feeder=true/duplex=true)
- [x] ใช้โฟลเดอร์สุ่มและ lock ของ `ScanSession` เดิม ลบผ่าน `Dispose` ใน `finally`; Cancel ล้มเหลวก็ต้องรอ native operation จบก่อน cleanup และเก็บหน้าที่อ่านได้เมื่อยกเลิก/ผิดพลาด
- [x] Build Release ทั้ง solution เปิด analyzers ตามปกติ: 0 warning / 0 error; แก้ assertion ตาม xUnit warnings เดิม 19 จุดในเทสต์ 11 ไฟล์ โดยคง predicate เดิม
- [x] `dotnet test tests/Yrk.PdfStudio.Core.Tests -c Release`: ผ่าน 3811, ล้มเหลว 0, ข้าม 10 (รวมหน่วยทดสอบ WinRT ใหม่ 45 กรณี)
- [x] วัด publish self-contained win-x64: ก่อน 166,876,337 bytes = 166.88 MB (159.15 MiB, 309 ไฟล์); หลัง 192,340,173 bytes = 192.34 MB (183.43 MiB, 311 ไฟล์); เพิ่ม 25.46 MB โดย MB = 1,000,000 bytes รอบวัดขนาดปิด analyzer เฉพาะ command line และฝั่งหลังใช้ Core ที่ build ตรวจแล้ว; รอบตรวจ Release ด้านบนเปิดตามปกติ
- [ ] ลองสแกนจริงผ่านแอป (L6270 5 แผ่น/สองหน้า/สีเทา/ยกเลิก): ไม่ได้สั่งเองตามข้อห้ามของ Ken
- หมายเหตุสภาพแวดล้อม: หลัง build ที่ได้ 0 warning แล้ว restore ระหว่าง publish/เทสต์รอบสุดท้ายมี NU1900 เพราะ sandbox ติดต่อ NuGet vulnerability feed ไม่ได้; ไม่ได้ปิด audit หรือ suppress warning และรอ refresh cache ผ่าน PowerShell ปกติ
- ไฟล์หลัก: csproj ของ App/Tests, `Scanning/WiaScannerService.cs`, `Scanning/WinRtFeederScanner.cs` (ใหม่), `Localization/th.json`, `WinRtFeederScannerTests.cs` (ใหม่), `plan.md`
- เทสต์เดิมที่ปรับ assertion เท่านั้น: `App/AccessibilityGuardTests.cs`, `App/AppConvertScanTests.cs`, `App/AppFormTests.cs`, `App/HomePageCardsTests.cs`, `App/HomePageTests.cs`, `App/MainWindowLayoutTests.cs`, `App/MessageDialogTests.cs`, `App/ReadingMarksUiTests.cs`, `ErrorUsageGuardTests.cs`, `ExportTests.cs`, `SignaturePhotoTests.cs`

## ขั้น 11d: หน้า Home — เครื่องมือเด่น + ใช้ล่าสุด (Ken อนุมัติ 2026-11-27) — `gpt-6.2-sol` · medium (ทำหลัง 11c เพราะชน th.json)
ที่มา: หัวข้อ "เครื่องมือที่ใช้บ่อย" ทำให้คนเข้าใจว่าแอปจำพฤติกรรม แต่จริงเป็นรายการตายตัว (`MainWindow.Home.cs:55`, บรีฟ 4.0)
1. **เปลี่ยนชื่อ + รายการ:** หัวข้อ "Frequently used tools" → **"Featured tools" / "เครื่องมือเด่น"**; ปุ่มแท็บ "Frequently used" → "Featured" / "เครื่องมือเด่น"; รายการ 8 ใบ (ลำดับนี้): `etax`, `certified`, `stamp`, `amount`, `scanpdf`, `convertscan`, `digital`, `dwg`; ตาราง 4×2 เหมือนเดิม; คงลิงก์ "เครื่องมือทั้งหมด →"
2. **แถวใช้ล่าสุด:** เหนือเครื่องมือเด่น หัวข้อ "Recently used" / "ใช้ล่าสุด" การ์ด 4 ใบ (แถวเดียว แบบการ์ดเดิม) ล่าสุดอยู่ซ้าย
   - บันทึกเมื่อผู้ใช้เปิดเครื่องมือจากหน้า Home/เมนู/ค้นหา (จุดเดียวที่ทุกทางผ่าน) เก็บแค่ id ล่าสุดไม่ซ้ำ สูงสุด 4 ใน `settings.json` ในเครื่องเท่านั้น ไม่เก็บชื่อไฟล์หรือจำนวนครั้ง
   - ยังไม่มีประวัติ → ใช้ค่าเริ่มต้น `combine`, `compress`, `word`, `sign`; มีไม่ครบ 4 → เติมจากค่าเริ่มต้นที่ยังไม่ซ้ำ
   - สวิตช์ "แสดงรายการล่าสุดในหน้าแรก" ปิด → แถวนี้แสดงค่าเริ่มต้นแทน (ไม่ใช้ประวัติ) และไม่บันทึกเพิ่ม; ปุ่มล้างรายการล่าสุดใน PrivacyDialog ล้างประวัติเครื่องมือด้วย
   - เพิ่มประโยคใน PrivacyDialog/นโยบายในแอปว่าเก็บ "เครื่องมือ 4 อย่างที่ใช้ล่าสุด" ในเครื่อง
   - id ที่ไม่รู้จัก (เช่นจาก settings เก่า) ข้ามไป ไม่แครช
3. **บั๊กภาพเงาตอนลากไฟล์:** ลากไฟล์มาที่หน้า Home แล้วกล่อง ToolTip/คำอธิบายของการ์ด (เช่น "แยก PDF…") ค้างทับการ์ดอื่น (รูปจาก Ken 2026-11-27) → หาสาเหตุก่อน แล้วปิด ToolTip/ป้ายตอนเริ่มลาก
4. **ไฟล์ล่าสุดขึ้นซ้ำ:** "AmRez-Trademarks-2026-11-26 (1).pdf" ขึ้น 2 แถว → ตรวจ `recent.json` ในเครื่อง (อ่านอย่างเดียว ห้ามแก้ไฟล์ผู้ใช้): ถ้า path เดียวกัน (ต่างตัวพิมพ์/รูปแบบ path) → เทียบ path แบบ normalize ตอนเพิ่ม; ถ้าคนละโฟลเดอร์ → แสดงชื่อโฟลเดอร์ต่อท้ายบรรทัดย่อยเฉพาะชื่อที่ซ้ำ
5. อัปเดตบรีฟ `docs/design/yrk-pdf-start-page-brief.md` ข้อ 4.0 ให้ตรง (ชื่อ, 8 ใบใหม่, แถวใช้ล่าสุด, เหตุผล)
- **ไฟล์ที่แก้ได้:** `MainWindow.Home.cs`, `MainWindow.xaml`, ไฟล์ settings/recent ที่เกี่ยวข้องใน `Services/`, `Views/PrivacyDialog.xaml(.cs)`, `Localization/th.json`, บรีฟข้อ 5, เทสต์
- **ทดสอบ:** เทสต์หน่วยของรายการล่าสุด (เพิ่ม/เลื่อน/ไม่ซ้ำ/สูงสุด 4/เติมค่าเริ่มต้น/ปิดสวิตช์/ล้าง/id ไม่รู้จัก), เทสต์ Home เดิมปรับตามรายการใหม่, คีย์แปลครบ, build analyzers 0; Claude ดูหน้าจอจริงทั้งไทย/อังกฤษ/โหมดมืด

## ขั้น 11e: แนวกระดาษที่ใส่ในถาดป้อน (Ken เลือก 2026-11-27) — `gpt-6.2-sol` · medium
ที่มา: Toshiba e-STUDIO2510AC (A3) ใส่ A4 ด้านยาวเข้าก่อน → ภาพถูกตัด เพราะ `WinRtFeederScanner` ไม่ตั้ง `FeederConfiguration.PageSize/PageOrientation` เครื่องจึงใช้ค่าตั้งต้น IsoA4/Portrait (กว้าง 21 ซม.) ผลอ่านจาก driver: ทั้งสองเครื่อง `CanAutoDetectPageSize=False`; Toshiba รองรับ A4/Letter แนวนอน + A3 แนวตั้ง; Epson L6270 รองรับแค่ A4/Letter/Legal แนวตั้ง (A5 ทั้งสองแนว)
1. **ตัวเลือกใหม่ในหน้าต่างสแกน:** "Paper feed" / "แนวกระดาษที่ใส่" ค่า "Short edge first" / "ด้านสั้นเข้าก่อน" (ค่าเริ่มต้น) และ "Long edge first" / "ด้านยาวเข้าก่อน" แสดงเฉพาะเมื่อ Paper source เป็น Feeder/Duplex; จำค่าไว้เหมือนการตั้งค่าสแกนอื่น
2. **ส่งให้เครื่อง (WinRT):** แปลง Paper size เป็น `PrintMediaSize` (Original → A4 ถ้าภูมิภาคใช้เมตริก ไม่งั้น Letter; ISO A3/A4/A5, JIS B4/B5, US Letter/Legal ตามชื่อ; ขนาดอื่น/กำหนดเอง → ไม่ตั้ง PageSize ใช้ทางเดิม) และแนว Short→Portrait, Long→Landscape; ตั้งเฉพาะเมื่อ `IsPageSizeSupported(size, orientation)` เป็นจริง
   - ไม่รองรับแนวที่เลือก แต่ขนาดใหญ่สุดที่รองรับในแนวตั้งกว้างพอ (เช่น A4 ยาวเข้าก่อน → A3 แนวตั้ง) → ใช้ขนาดนั้นแทน + notice
   - ไม่รองรับเลย → คงค่าตั้งต้นของเครื่อง + notice "This scanner cannot take this paper long edge first; insert it short edge first." (มีคำแปลไทย)
   - ไม่หมุนภาพเอง (เนื้อหาเอกสารอาจตั้งหรือนอนก็ได้) ให้ใช้ปุ่มหมุน/หมุนอัตโนมัติเดิม
3. **ทาง WIA (fallback):** ไม่ตั้งแนว; ถ้าเลือกด้านยาวเข้าก่อนให้เพิ่ม notice เดียวกัน
- **ไฟล์ที่แก้ได้:** `Scanning/WinRtFeederScanner.cs`, `Scanning/WiaScannerService.cs` (notice เท่านั้น), คลาสการตั้งค่าสแกน (`ScanSettings` และที่บันทึกค่า), `Views/ScanDialog.xaml(.cs)`, `Localization/th.json`, เทสต์
- **ทดสอบ:** เทสต์หน่วยการแปลงขนาด/แนว + fallback (ใช้ delegate `IsPageSizeSupported` ปลอม แบบ `PickFormat`), ตัวเลือกแสดง/ซ่อนตาม Paper source, คีย์แปลครบ, build analyzers 0; Ken ลองจริง: Toshiba A4 ด้านยาวเข้าก่อนได้ภาพครบทั้งแผ่น

## ขั้น 11f: ค่า dpi ตั้งต้น 200 + ข้อความเครื่องตอบช้า + เช็กถาดว่าง (Ken ตกลง 2026-11-27) — `gpt-6.2-sol` · medium
ที่มา: Epson L6270 ผ่าน Wi-Fi (WSD) ช้ามาก: ค่าตั้งต้นของเครื่อง JPEG สี 100 dpi ใช้ 134 วิ/2 หน้า; สี 300 dpi ค้างกลางแผ่นหรือได้ 0x800705B4; ถาดว่างได้ 0x80004005 (ข้อความทั่วไป)
1. **dpi ตั้งต้น 200:** ค่าเริ่มต้นใน `AppSettings.ScanDpi` และ preset "Color document"/"B&W document" (ตามที่มีอยู่จริง) ที่ใช้ 300 → 200; preset Photo คงเดิม; ผู้ใช้เดิมที่บันทึกค่าไว้แล้วไม่เปลี่ยน (ไม่ migrate settings.json)
2. **เครื่องตอบช้า:** 0x800705B4 (timeout) และกรณียกเลิกแล้วเครื่องไม่หยุดภายใน `CancelWaitLimit` → ข้อความใหม่ "The scanner is responding slowly. Try 150 dpi, or use the scanner maker's driver or a USB cable." (มีคำแปลไทย) ใช้รหัสใน ErrorCatalog ตามแบบเดิม (เพิ่มรหัสใหม่ถ้าจำเป็น)
3. **เช็กถาดว่างก่อนสแกน (ถาดป้อน/สองหน้า):** ใน `WiaScannerService` ตอนอ่าน PnP ID บน STA ให้อ่าน WIA `Document Handling Status` (3087) ถ้ามีค่าและบิต FEED_READY (0x01) เป็น 0 → โยน error ถาดว่าง (0x80210003 / YRK-SCN-004) ทันทีโดยไม่สั่งสแกน; อ่านไม่ได้/ไม่มี property → สแกนตามเดิม (ห้ามบล็อก)
- **ไฟล์ที่แก้ได้:** `Scanning/WiaScannerService.cs`, `Scanning/WinRtFeederScanner.cs`, ไฟล์ preset/ค่าตั้งต้นสแกน, `AppUpdater.cs` (AppSettings), ErrorCatalog, `Localization/th.json`, เทสต์
- **ทดสอบ:** เทสต์หน่วย: dpi ตั้งต้น/preset, การแปลง 0x800705B4 → ข้อความใหม่, ตรรกะ FEED_READY (มีกระดาษ/ว่าง/ไม่มี property) ผ่านฟังก์ชันที่รับค่า property ได้; คีย์แปลครบ; build analyzers 0; Ken ลองจริง: Epson ถาดว่าง → ข้อความถาดว่าง

## ขั้น 12a: ผลตรวจทั้งรุ่นรอบ 2 (Codex read-only gpt-6.2-sol high, 2026-11-28 ที่ 3d48118; Claude ยืนยันในโค้ดเฉพาะข้อ ✔)
ผล 10g ทั้ง 6 ข้อยังอยู่ ไม่ถูกย้อน; ไม่พบคำแปลไทยขาด
1. ✔ **สูง** `RecentFiles.LoadItems`: `recent.json` ที่มี `null` (เช่น `[null]`) → `times.TryGetValue(null)` โยน ArgumentNullException ตอนเริ่มแอป เปิดแอปไม่ได้ → ข้าม null/ว่างตอน `Load()` — `gpt-6.2-sol` · medium
2. ✔ **Ken ตัดสิน 2026-11-28: ไม่ลบในโฟลเดอร์ผู้ใช้เลย** `StaleFileCleanup`: ไฟล์ `~*.yrk-saving/.yrk-writing` ในโฟลเดอร์ผู้ใช้ (โฟลเดอร์ของไฟล์ล่าสุด) เคยลบเมื่อเก่ากว่า 14 วัน (10f) แต่อาจเป็นสำเนาเดียวหลังบันทึกล้ม → `App.xaml.cs` ไม่ส่งโฟลเดอร์ของไฟล์ล่าสุดให้ตัวกวาดอีก; คงการกวาด `%TEMP%` (staging 1 วัน) และ `RecoveryStore.Folder` ของแอป (14 วัน) ตามเดิม; เทสต์เดิม "15 วันถูกลบ" ให้ใช้โฟลเดอร์ของแอป + เทสต์ใหม่ว่าโฟลเดอร์ของไฟล์ล่าสุดไม่ถูกแตะ — `gpt-6.2-sol` · medium (ลบไฟล์ผู้ใช้ → Claude ตรวจทุกบรรทัด)
3. ✔ กลาง `WinRtFeederScanner`: ยกเลิกแล้วเครื่องไม่หยุดใน 30 วิ → อ่านไฟล์และลบโฟลเดอร์ทันทีทั้งที่ driver อาจยังเขียน ไฟล์ภาพเอกสารค้างใน temp ได้ ~1 วัน → เมื่อหมดเวลาให้ UI ไปต่อได้ แต่ลบโฟลเดอร์หลังงาน driver จบจริง (ต่อท้าย completion) — `gpt-6.2-sol` · high
4. กลาง (ยังไม่ยืนยันเอง) `WiaScannerService`: ช่วงเช็กถาดก่อนเข้า WinRT (Connect/อ่าน 3087 บน STA) ยกเลิกไม่ได้ถ้า COM ค้าง → ใส่เวลารอสูงสุดในช่วงนี้ด้วย
5. ✔ ต่ำ `PrivacyDialog.OnClearRecent`: `HomeRecentTools.Clear()` ไม่บอกว่าบันทึก settings.json สำเร็จไหม (`AppSettings.Update` คืนเงียบเมื่ออ่านไม่ได้) → ปุ่มถูกปิดทั้งที่ประวัติยังอยู่
6. ✔ กลาง (ความเป็นส่วนตัว) Backup "General settings" คัดลอก settings.json ทั้งไฟล์รวม `RecentTools` → ตัดฟิลด์นี้ออกตอนส่งออกและตอนนำเข้า
7. ✔ กลาง (ไม่ตรงแผน 11d ข้อ 2) บันทึกใช้ล่าสุดเฉพาะใน `OnHomeCardClick` (MainWindow.Home.cs:537) ก่อนเปิดเครื่องมือ: เปิดจากเมนูไม่นับ, กดการ์ดแล้วยกเลิกเลือกไฟล์ก็นับ → ย้ายไปจุดร่วมหลังเครื่องมือเปิดจริง
8. ✔ ต่ำ `AppSettings.ScanPaperByPreset` เป็น `null` จาก settings.json ที่แก้มือ → หน้าสแกน NullReferenceException → แปลง null เป็น dictionary ว่างตอนโหลด
9. ต่ำ (ยังไม่ยืนยันเอง) `PdfSignatureVerifier` เทียบ XMP ทิ้ง whitespace ในค่าข้อความ `xml:space="preserve"` → เปลี่ยนช่องว่างในค่าแล้วยังเห็นว่าเหมือนเดิม (ผลกระทบน้อย: เป็น metadata ไม่ใช่เนื้อหาหน้า)
- เก็บกวาดเพิ่ม: `reportError`/`gate` ใน `WinRtFeederScanner` ไม่มีที่กำหนดค่าแล้วหลังตัด progress
- **ไฟล์ที่แก้ได้:** `Services/RecentFiles.cs`, `Services/StaleFileCleanup.cs` (ถ้า Ken เลือก), `Scanning/WinRtFeederScanner.cs`, `Scanning/WiaScannerService.cs`, `Services/HomeRecentTools.cs`, `Views/PrivacyDialog.xaml.cs`, `Services/Backup/*`, `MainWindow.Home.cs`, `MainWindow.xaml.cs`, `Services/AppUpdater.cs`, `Core/Pdf/Signatures/PdfSignatureVerifier.cs`, เทสต์
- **ทดสอบ:** เทสต์หน่วยแต่ละข้อ (recent.json `[null]`, ScanPaperByPreset null, backup ไม่มี RecentTools, บันทึกจากเมนู/ยกเลิกไม่นับ, cancel หมดเวลาโฟลเดอร์ถูกลบหลัง completion ด้วย operation ปลอม), เทสต์ทั้งชุด, analyzers 0

## ขั้น 12: ตรวจรอบสุดท้าย + ปล่อยรุ่น (แชตหลัก, Ken ยืนยันทุกขั้น)
- Codex read-only ตรวจ diff ทั้งรุ่น, เทสต์ทั้งชุด, changelog (`gpt-6-luna` · low), รวมหน้าเว็บ B จาก worktree, build/เซ็น/push/release
- ตัวติดตั้งจริง (Velopack) ต้องโหลด `pdfium.dll` ได้หลัง 2b ใส่ `DefaultDllImportSearchPaths(SafeDirectories)` และรหัสผ่านไทยเปิดไฟล์ได้ (password เปลี่ยน ANSI → UTF-8); รวม branch หน้าเว็บ `claude/elegant-satoshi-6f460f` (Ken อนุมัติแล้ว)

## ส่งงาน
- ส่ง implementer ทีละ 2–3 ขั้น: (1+2a) → (2b+3) → (4) → (5+6) → (7+9) → (8) ; ขั้น 10–11 Claude ทำระหว่างนั้น
- หน้าเว็บ B: เปิด session แยกใน worktree ตอนเริ่มขั้น 1

## วิธีตรวจทั้งรุ่น
- เทสต์ทั้งชุดผ่าน 10 รอบติด, analyzers 0, fuzz ไม่มีแครช, Stryker ตามเกณฑ์
- Ken ลองจริง: เปิด/บันทึก/เซ็น/ปิดทับ/สแกน, Narrator, ติดตั้ง-ถอน GitHub และ MSIX ทดสอบ

## สถานะ
- [x] ขั้น 0 บันทึกแผน
- [x] ขั้น 1 เทสต์ไม่เสถียร 4 ตัว
- [x] ขั้น 2a analyzers กลไก (เหลือ CA1861 96 ข้อในเทสต์ + CA1822 19 ข้อ ย้ายไป 2b)
- [x] ขั้น 2b analyzers ต้องคิด + Security เป็น error
- [x] ขั้น 3 ชุด PDF ตัวอย่าง + ความเร็ว
- [x] ขั้น 4 fuzz + แก้แครช (SharpFuzz 2.3.0 + libfuzzer-dotnet v2025.05.02.0904; 15 เป้าหมาย ๆ ละ 10 นาที; เจอ 6 จุด แก้ครบ; ดู tools/Fuzz/README.md)
- [x] ขั้น 5 Stryker
  - Core: UpdateSignature 96%, CosCrypt 95% (ที่เหลือเป็นข้อความ exception และ equivalent); App: Manifest 90%, Reader 79%, Writer 78%, Coordinator 71%, VerifiedUpdateSource 69% — ตัวที่รอดเป็นการล้างหน่วยความจำ, ConfigureAwait, รั้วซ้ำซ้อน และ HttpClient ดาวน์โหลดลายเซ็นที่ไม่มี seam (ไม่แก้ src); เหตุผลรายตัวใน tests/MUTANTS-STEP5.md
  - รัน Stryker ฝั่ง App ต้องตั้ง YRK_STRYKER=1 และรันจาก tests/Yrk.PdfStudio.Core.Tests; ตัวกรองไม่รวมเทสต์ WPF; build ครั้งแรกนาน ~18 นาที
- [x] ขั้น 6 ปุ่มคัดลอกแจ้งปัญหา
  - ใช้รหัสใหม่ YRK-SIG-027–030 เพราะ YRK-SIG-023–026 มีความหมายเดิมใช้อยู่แล้ว; อัปเดตตารางรหัสและคู่มือ th/en
  - Release: เทสต์กลุ่มที่กำหนด 249/249 และเทสต์ใหม่ 18/18 ผ่าน; build 0 errors, มี xUnit analyzer warnings เดิม 16 รายการในเทสต์นอกขอบเขต (ไม่มี warning ในไฟล์ที่เพิ่ม/แก้ของขั้นนี้)
- [x] ขั้น 7 คีย์บอร์ด + AutomationProperties (guard: AccessibilityGuardTests; ScanCleanup ตั้ง Enter=Cancel เมื่อมีหน้าว่างที่จะลบ; ยังรอ Ken ลอง Narrator)
- [x] ขั้น 8 ข้อมูลผู้ใช้ตอนถอนการติดตั้ง (แบบ ก: เก็บไว้ + คู่มือบอกโฟลเดอร์; ส่วน Store รอขั้น 11)
- [x] ขั้น 9 ใช้งานนาน (YRK_SOAK=1; GDI/USER นิ่ง 28/32; ไม่รั่ว แต่ไฟล์ 500 หน้าใช้ private ~1 GB และไม่คืนหลังปิด ไม่โตเมื่อเปิดซ้ำ; ยังรอ Ken เปิดทิ้งหลายชั่วโมง)
- [x] ขั้น 9b-1 หาสาเหตุไฟล์ 500 หน้าไม่คืนหน่วยความจำ (ผลวัดอยู่ในส่วนขั้น 9b)
- [x] ขั้น 9b-2 แก้ข้อ 1-3 (ล้าง Image/Thumbnail + บีบ LOH ตอนปิดเอกสาร >50 หน้า, ปล่อย thumbnail นอกช่วงเห็น, GCConserveMemory=5 เก็บไว้เพราะ YRK_PERF ไม่ช้าลง); private หลังปิด 500 หน้า 1083 -> ~810-860 MiB, assert <= 960 MiB; virtualize ไม่ทำ (จดเป็นงานหลัง 2.0.0)
- [x] ขั้น 10 ตรวจความปลอดภัยชั้น 3 (ผลอยู่ใต้ขั้น 10)
- [x] ขั้น 10a รหัสผ่านแล้วงานไม่หาย
- [x] ขั้น 10b + regression fix ปิดทับไม่เหลือข้อมูลเดิม (ExtGState/Shading/Pattern พิสูจน์การใช้จริง ไม่ fail ไฟล์ Word)
- [x] ขั้น 10c ตรวจลายเซ็น ByteRange + ลายเซ็นทีหลัง (gap=hex ล้วน+ตรง /Contents, key ซ้ำ=Invalid, ลายเซ็นทีหลังต้องผ่าน crypto, XMP ยกเว้นเฉพาะ ModifyDate/MetadataDate/InstanceID/History/Producer)
- [x] ขั้น 10d แสดงผลตรวจไม่ครบ (สีเหลือง "ถูกต้อง แต่ยังตรวจการเพิกถอนไม่ได้" เฉพาะ Valid+Trusted+ไม่ได้ตรวจ revocation, ป้าย SHA-1, อ่าน OCSP ฝังใน DSS ก่อนใช้เน็ต; เทสต์สว่าง/มืด)
- [x] ขั้น 10e เก็บกวาด (จำกัดแพ็กเกจ 512 MiB ตรวจขนาดประกาศ+นับ byte, .bad ซ้ำได้เก็บ 3 ชุด, กวาด yrk-backup-*/~*.yrk-saving/~*.yrk-writing เก่ากว่า 1 วันในโฟลเดอร์ของแอปเท่านั้น, บันทึกทับล้มแล้วบอกที่เก็บไฟล์)
- [x] ขั้น 10f แก้หลังตรวจ 10e (ใช้ตัวดาวน์โหลดของ Velopack เหมือนเดิม, เก็บไฟล์กู้คืนในโฟลเดอร์ผู้ใช้ 14 วัน; เพิ่ม/ปรับเทสต์แล้ว แต่ build และสร้าง docs/error-codes.md ใน sandbox ค้าง ต้องรันยืนยันภายนอก)
- [x] ขั้น 7b แถบด้านซ้าย: F4 + จำสถานะ (F4 ไม่ชน binding เดิม ปล่อย ComboBox/Alt+F4/ตอนมี dialog; จำค่าล่าสุดที่ผู้ใช้สลับเอง, เปิดแถบโดยโค้ด 3 จุดไม่บันทึกทับ; เทสต์ทั้งชุดผ่าน)
- [x] ขั้น 10g แก้จากผลตรวจทั้งรุ่น (6 ข้อ: NextStep args, key ซ้ำในไฟล์เข้ารหัส, XMP เชิงความหมาย, Type 3 ในการปิดทับ, ชื่อตัวกวาด, ข้อความเปิดหลายแท็บแปลตอนแสดง; เทสต์ 3742 ผ่าน)
- [ ] ขั้น 11 ศึกษาสองช่องทาง + กุญแจ
  - [x] Store Policies: 7.20 มีผล 2026-10-22 ไม่มีฉบับใหม่ ข้อที่เกี่ยวกับ YRK ไม่เปลี่ยน; จดใน `docs/microsoft-store-research.md` ส่วน "ตรวจซ้ำ 2026-11-26" (2026-11-26)
  - [ ] MSIX อ่าน `%LOCALAPPDATA%\YRK\EasyPdf\` ของรุ่น GitHub ได้ไหม (Ken ติดตั้งเองด้วยสิทธิ์ admin)
  - [ ] Ken ยืนยันสำเนากุญแจเซ็นอัปเดตนอกเครื่อง
  - [x] (Codex gpt-6.1-sol medium; Release build analyzers 0 warning; เทสต์ Locali|Translation|Privacy 31/31; MSIX `msix-test/` build ก่อนแก้นี้ ยังไม่มีข้อความใหม่) ข้อความเตือนรุ่น Store ใน PrivacyDialog: ตอนนี้ทุกรุ่นขึ้น "ถอนแล้วไม่ลบโฟลเดอร์ข้อมูล" ซึ่งผิดสำหรับ MSIX (ผลทดสอบ 2026-11-11: ถอนแล้วข้อมูลหาย) → รุ่นที่ `UsesStoreUpdates` ต้องเตือนว่าถอนแล้วข้อมูลที่สร้างในรุ่นนี้หาย ให้สำรองก่อน
- [x] ขั้น 11b สแกนจากถาดป้อนต่อเนื่อง + ข้อความตามแหล่งกระดาษ (ข้อ 1–3: Release App analyzers 0 warning/0 error; เทสต์ filter Scan|Wia|Locali|Translation ผ่าน 412, ข้าม benchmark 1)
- [x] ขั้น 11c ข้อ 1–3 และทดสอบอัตโนมัติ ถาดป้อน/สองหน้าใช้ Windows.Devices.Scanners (Release analyzers 0 warning/0 error; เทสต์ผ่าน 3811 ข้าม 10; ยังไม่สั่งสแกนจริง และมีหมายเหตุ NuGet audit ด้านบน)
- [x] ขั้น 11d หน้า Home: เครื่องมือเด่น + ใช้ล่าสุด + ภาพเงาตอนลาก + ไฟล์ล่าสุดซ้ำ (Claude ทำเองเพราะโควตา Codex หมด; Release App build 0 code warning เหลือ NU1900 ของ NuGet; ข้อ 3 ปิด ToolTip ตอนลากไฟล์เข้าหน้าต่าง; ข้อ 4 normalize path ตอนเพิ่ม + แสดงชื่อโฟลเดอร์เมื่อชื่อไฟล์ซ้ำ เพราะ recent.json ตอนนี้ไม่มีรายการซ้ำให้ยืนยันกรณีจริง; เทสต์ทั้งชุด 3823 ผ่าน/ข้าม 10/ล้ม 1 (AppScanLayoutTests อ่าน ScanSource=Feeder จาก settings.json จริงของ Ken ไม่เกี่ยวกับ 11d); Claude ยังต้องดูหน้าจอจริงไทย/อังกฤษ/โหมดมืด)
- [ ] ขั้น 11c ลองจริง (2026-11-27 รอบแรก Epson: แอปขอภาพไม่บีบอัด 300 dpi สี → 0x800705B4 หมดเวลา; รอบสองกระดาษติดครึ่งแผ่น แอปรอไม่จบ ปุ่มยกเลิกดูเหมือนกดไม่ได้ → แก้ใน c70c17d: ขอ JPEG/PNG ก่อน, ยกเลิกไม่ทำบน UI thread + รอสูงสุด 30 วิ + ขึ้น "กำลังยกเลิก…", ถาดว่างแจ้งข้อความ) — รอ Ken ลองใหม่: Epson 5 แผ่น, ถาดว่าง, ยกเลิกกลางคัน, Toshiba สองหน้า
- [x] ขั้น 11d ดูหน้าจอจริง (Claude 2026-11-28, build 04bf54e, จอ 125%): ไทย/อังกฤษ × สว่าง/มืด ผ่าน ข้อความไทยไม่ตกขอบ ใช้ล่าสุดเป็นชิปบรรทัดเดียว; ที่ 1366 DIP เห็นเครื่องมือเด่นครบ 8 ใบ (ขอบล่าง ~698 DIP) และแผงไฟล์ล่าสุดด้านขวา; หน้าต่างแคบ (~1093×614 DIP) แผงไฟล์ล่าสุดซ่อน และเห็นเครื่องมือเด่นแถวแรกแถวเดียว (เลื่อนลงดูได้); ชื่อการ์ด "ใบกำกับภาษี (e-Tax Invoice)" เคยตัดบรรทัดกลางวงเล็บ → แก้แล้ว (ในวงเล็บใช้ no-break space/hyphen เฉพาะบนการ์ด) ดูภาพจริงแล้วขึ้นบรรทัดก่อนวงเล็บ
- [x] ขั้น 11d ให้ Ken ตัดสิน (Ken: แก้ทั้งสองข้อ) → 4692b20: ใช้ล่าสุดเป็นชิปบรรทัดเดียว เห็นเครื่องมือเด่นครบ 8 ใบที่ 1366×768; ชื่อการ์ดจำนวนเงินตัดหลัง "จำนวนเงิน" (U+200B เฉพาะบนการ์ด)
- ผลลองจริงรอบ 2 (2026-11-27): Epson ยกเลิกกลางคัน ✔ (หยุดใน 30 วิ กระดาษออกครบ); Epson ถาดป้อนยังค้างตอนรับภาพ ✘; Epson ถาดว่างได้ 0x80004005 แทนข้อความถาดว่าง ✘; Toshiba ได้ 0x80000019 → แก้ 90e8656 (ส่ง progress ผ่าน AsTask) แล้ว Toshiba Feeder/Duplex ✔; A4 ด้านยาวเข้าก่อนถูกตัด → ขั้น 11e
- [x] ขั้น 11e แนวกระดาษที่ใส่ในถาดป้อน — **ย้อนออกแล้ว** (Ken ตกลง 2026-11-27: ไดรเวอร์ WSD ของทั้งสองเครื่องไม่ทำตามขนาด/แนว/พื้นที่ที่สั่ง Toshiba ส่ง A4 แนวตั้งเสมอ แม้ตั้ง IsoA4 Landscape หรือ SelectedScanRegion 11.69×8.27; 503 ที่เห็นมาจากเครื่องหลับ) → แทนด้วยไอคอนกระดาษแนวตั้ง + ข้อความ "ใส่แนวตั้ง" ตอนเลือกถาดป้อน; เดิม (Release App build ผ่าน มีเฉพาะ NU1900; เทสต์ Scan ผ่าน 393 ข้าม benchmark 1; รอ Ken ยืนยัน Toshiba A4 ด้านยาวเข้าก่อนกับเครื่องจริง)
- [x] ขั้น 11f dpi ตั้งต้น 200 + ข้อความเครื่องตอบช้า + เช็กถาดว่าง (Release App build ผ่าน มีเฉพาะ NU1900; เทสต์ Scan ผ่าน 400 ข้าม benchmark 1; รอ Ken ยืนยัน Epson ถาดว่างกับเครื่องจริง)
- [x] Epson ลองใหม่หลัง 90e8656: ยังค้างแผ่นที่ 2 (300 dpi สี); สคริปต์ตรงไม่ผ่านแอปก็ค้าง → ไม่ใช่บั๊กแอป แต่ WSD ผ่าน Wi-Fi ช้า (100 dpi = 67 วิ/หน้า) → ขั้น 11f; เดิมว่าถ้ายังค้าง → ให้ถาดป้อนสลับไป WIA เองเมื่อ WinRT เงียบ / เช็กถาดว่างก่อนสแกน (WIA document handling status)
- ผลลองจริงรอบ 3 (2026-11-27 เย็น, build 7759b15): Epson ถาดว่าง → "The feeder is empty" YRK-SCN-004 ✔; ไอคอนกระดาษแนวตั้ง + ข้อความใหม่ ✔; ยังไม่ได้ลอง: Toshiba สแกนแนวตั้งหลังย้อน 11e, ข้อความเครื่องตอบช้า (Epson 300 dpi สี), dpi 200 กับผู้ใช้ใหม่
- ผลลองจริงรอบ 4 (Toshiba, build 7759b15): แนวตั้ง 200 dpi (preset Color document) → 0x80000019 (กระดาษออก ไม่มีภาพ) ✘; แนวนอน 300 dpi → 0x80000019 ✘; แนวตั้ง 300 dpi → ผ่าน แต่ภาพกลับหัว 180°. สงสัย: (1) Toshiba WSD รับ 200 dpi ไม่ได้ (ยืนยันแค่ 1 ครั้ง) → ถ้าจริง ค่าตั้งต้น 200 จะทำให้ Toshiba ล้ม ต้องเลือก dpi ที่เครื่องรองรับจริง/ลองใหม่ที่ 300 อัตโนมัติ (2) แนวนอน (มาตรฐานของเครื่อง A3) ล้มทั้งที่ตอนบ่ายเคยผ่าน → ทดสอบซ้ำด้วยสคริปต์ (3) ข้อความ "ใส่แนวตั้ง" อาจไม่เหมาะกับเครื่อง A3 (4) แนวตั้งได้ภาพกลับหัว
- [x] ผลลองจริงรอบ 5 (Toshiba + Epson, 2026-11-27 ค่ำ): สคริปต์ตรง Toshiba ผ่านทุกแบบ (แนวตั้ง 200/300, แนวนอน 300, มี WIA connect ก่อนก็ผ่าน; Toshiba ดึงทั้งถาดแม้สั่ง 1 แผ่น) → ต้นเหตุ 0x80000019 คือแอปเปิดอ่านไฟล์หน้าระหว่างที่ driver ยังสแกน; build ทดสอบที่ไม่อ่านระหว่างสแกน: Toshiba 200 dpi แนวตั้ง 3/3 + แนวนอน 3/3 ✔ → แก้ในโค้ดหลัก (อ่านหน้าทั้งหมดหลังงานจบ). แนวนอนผ่านแต่เนื้อหาถูกตัด (driver ส่ง A4 แนวตั้งเสมอ) → ข้อความ "ใส่แนวตั้ง" ถูกแล้วทั้งสองเครื่อง. Epson 200 dpi ในแอปยังค้างแผ่น 2 (เหมือนสคริปต์) → ปัญหา WSD ผ่าน Wi-Fi; Cancel ได้ "Scanning cancelled… pages kept" (0 หน้า) ภายในเวลา
- [ ] **ยังไม่จบ: Toshiba 0x80000019 ในแอปยังเกิดเป็นบางครั้ง** — build ที่ไม่อ่านไฟล์ระหว่างสแกน: Feeder แนวตั้ง/แนวนอนผ่าน แต่ Duplex 200 dpi ล้ม; สคริปต์ตรง (ไม่มี progress) ผ่าน 8/8 ครั้งรวม Duplex 200 dpi (4 ภาพ 14 วิ). ความต่างที่เหลือ: แอปรับ progress ผ่าน AsTask(IProgress), รันบน thread pool (MTA), โฟลเดอร์ชั่วคราวมีช่องว่าง "YRK PDF", ตั้ง Duplex=false ตอน Feeder. รอบหน้า: ลองตัด progress ออกทั้งหมดก่อน (นับหน้าจากไฟล์ตอนจบ) แล้วทดสอบ Duplex ซ้ำ 3 ครั้ง; ถ้ายังล้ม → ลองโฟลเดอร์ไม่มีช่องว่าง/STA
- [x] รันเทสต์ทั้งชุดหลัง commit "feeder reads pages after the job ends" (ล้ม 2 ที่ 200% → แก้ใน d2dee34 แล้วทั้งชุดผ่าน ล้ม 0; 2026-11-28 ลบตัวแปร `reportingFinished` ที่เหลือจากการตัด progress ให้ build กลับเป็น 0 code warning)
- [x] ~~รอบหน้า: Epson หลังติดตั้ง Epson Scan 2 หรือต่อ USB~~ **ยกเลิก (Ken 2026-11-28): เครื่อง Epson L6270 ถูกยกออกไปแล้ว ไม่มีให้ทดสอบ** ปล่อยรุ่นโดยไม่ยืนยัน Epson ผ่าน WSD เพิ่ม; ที่ยืนยันแล้ว: ถาดว่าง ✔ ยกเลิก ✔ ไอคอนแนวตั้ง ✔; ค้างแผ่น 2 ผ่าน Wi-Fi = ข้อจำกัด WSD (สคริปต์ตรงก็ค้าง) ใช้คำแนะนำในคู่มือแทน; ข้อความเครื่องตอบช้ายังไม่เคยเห็นกับเครื่องจริง (มีเทสต์หน่วยแล้ว); เดิม: พิจารณาคำแนะนำ "ใช้ไดรเวอร์ผู้ผลิต/USB" ในคู่มือหรือข้อความเมื่อเป็น Epson ผ่าน WSD; ข้อความยกเลิกตอน 0 หน้าไม่ควรบอกว่า "เก็บหน้าไว้แล้ว"; ยังไม่เห็นข้อความเครื่องตอบช้ากับเครื่องจริง
- [x] ขั้น 12a ตรวจทั้งรุ่นรอบ 2 (Codex 2026-11-28: 9 ข้อ ผลอยู่ใต้ขั้น 12a)
- [x] ขั้น 12a แก้ตามผลตรวจ (ข้อ 2 Ken เลือก: ไม่ลบในโฟลเดอร์ผู้ใช้) — 26cface (ชุด A) + d6cf7f0 (ชุด B); เทสต์ทั้งชุด 3860 ผ่าน/0 ล้ม/10 ข้าม; Claude ตรวจ diff ผ่าน: ตัวกวาดเหลือแค่ %TEMP% + RecoveryStore, backup ตัด RecentTools ทั้งส่งออก/นำเข้า (คงค่าเครื่องปลายทาง), ทางสแกนปกติยังไม่มี progress และอ่านหน้าหลังงานจบ (เหมือน build ที่รอ Toshiba ทดสอบ), ยกเลิกหมดเวลาไม่อ่านไฟล์และลบโฟลเดอร์หลัง driver จบ. รับไว้: ข้อ 7 จับการเปิดเครื่องมือจากชนิดหน้าต่าง + เทียบข้อความสถานะ (pdfa/unprotect/addtext/addpicture) ถ้าข้อความเปลี่ยนจะแค่ไม่นับ ไม่แครช; ทาง bridge WinRT ล้ม (หายากมาก) วนเช็กสถานะทุก 50 ms จนกว่า driver จบ
- [x] release notes 1.2.6 th/en (`docs/release-notes/1.2.6.md`, gpt-6-luna เขียน + Claude แก้ชื่อเครื่องมือ/ปุ่มให้ตรงแอป 2026-11-29); ถ้าแก้โค้ดเพิ่มก่อนปล่อย (เช่น Toshiba) ต้องอัปเดตไฟล์นี้
- [x] ตรวจคำแปล (ค่าฐานใหม่ 52 ไม่มีข้อความหน้าจอขาด) + build คู่มือ PDF th/en (45770cc, 2026-11-29)
- [x] รวม branch หน้าเว็บ B `claude/elegant-satoshi-6f460f` เข้า main (d594004, 2026-11-29; แก้เฉพาะ site-src 3 ไฟล์) — ยังไม่ build/อัปโหลดหน้าเว็บ ทำหลังปล่อยรุ่นตามขั้นตอนเดิม; worktree เดิมลบได้หลังปล่อยรุ่น
- [x] ขั้น 12 ตรวจรอบสุดท้าย + ปล่อยรุ่น — ปล่อย 1.2.6 แล้ว 2026-12-01, push ซอร์สและอัปโหลดหน้าเว็บแล้ว ตรวจออนไลน์ผ่าน (เดิม เหลือ: Toshiba ผ่านครบ 30 พ.ย. (Duplex 200 dpi 3/3 เทา/สี/ขาวดำ 3 แผ่น = 6 หน้า, Feeder ขาวดำ 200 dpi 3 หน้า, ไม่มี 0x80000019; หน้ากลับหัว = Ken วางกลับหัวตั้งใจ, หน้า 11 มีรอยปากกาจริงจึงไม่ใช่หน้าว่าง), Ken ลองอัปเดตจริงหลังปล่อยรุ่น (29 พ.ย. ผ่าน: F4, หน้าแรก, Narrator อ่านชื่อ+คำอธิบาย (ประเภท "button" เป็นอังกฤษเพราะ WPF ไม่มีภาษาไทย ไม่แก้), ขยายเต็มจอ แก้ที่ 17d9354; เปิดทิ้งนาน: เริ่ม 29 พ.ย. 22:03 เปิด __Be_With_You__Tiff-RD.pdf 5.8 MB ค่าเริ่มต้น 480 MB → 30 พ.ย. 08:05 (10 ชม.) 485 MB, ตอบสนองปกติ, CPU รวม 15 วินาที, Ken ลองเลื่อน/ซูม/ปิดปกติ = ผ่าน), ยืนยันสำเนากุญแจ, ตั้งเลขรุ่น 1.2.6, build/เซ็น/push/release)

## ส่งต่อ (2026-11-26)
- ผลเทสต์ทั้งชุด 10 รอบติดที่ 083ae11: ผ่านทุกรอบ (3742 ผ่าน, 0 ล้ม, 10 ข้าม; รอบละ 4–5.5 นาที) = เกณฑ์ "10 รอบติด" ผ่าน
- ทำแล้ว: ขั้น 0–10g, 7b, 8 (commit ครบ ยังไม่ push อะไร)
- ถัดไป ขั้น 11 (Claude + Ken): ทดสอบ `make-test-msix.ps1` ว่า MSIX อ่าน `%LOCALAPPDATA%\YRK\EasyPdf\` ได้ไหม, อ่าน Store Policies แล้วอัปเดต `docs/microsoft-store-research.md`, Ken ยืนยันสำเนากุญแจนอกเครื่อง, แล้วทำข้อความเตือนรุ่น Store ของขั้น 8
- ขั้น 12 (แชตหลัก, Ken ยืนยันทุกขั้น): Codex read-only ตรวจรอบสุดท้าย, changelog (`gpt-6-luna`), `build\build-guide.ps1` (คู่มือแก้ส่วนถอนการติดตั้งแล้ว), รวม branch เว็บ `claude/elegant-satoshi-6f460f`, build/เซ็น/push/release
- Ken ต้องลองเองก่อนปล่อย: อัปเดตจริงผ่าน GitHub 1 ครั้ง (ทางดาวน์โหลดถูกแก้แล้วคืนกลับใน 10e/10f), F4 บนจอ, Narrator 2–3 หน้าต่าง, เปิดทิ้งหลายชั่วโมง
- ข้อที่รับไว้ไม่แก้: `/Cont#65nts` หรือคอมเมนต์ก่อนค่า /Contents → ขึ้น Invalid (ไม่เคยเป็น Valid ผิด), ไฟล์ `.bad1` ที่ผู้ใช้สร้างเอง

## ส่งต่อ (2026-11-27 ค่ำ, ก่อน Ken clear session)
- **ทำถึง:** 11d ✔, 11e ย้อนออกแล้ว (driver ไม่ทำตามแนว/ขนาด), 11f ✔ (dpi 200, ข้อความตอบช้า, เช็กถาดว่าง), แก้ Toshiba: progress ผ่าน AsTask (90e8656) + อ่านหน้าหลังงานจบ (44fadde)
- **ยังไม่ผ่าน:** Toshiba 0x80000019 ในแอปยังเกิดเป็นบางครั้ง (ล่าสุด Duplex 200 dpi) ทั้งที่สคริปต์ตรงผ่าน 8/8 → ดูรายการ "ยังไม่จบ" ในสถานะ; Epson ผ่าน Wi-Fi ค้างแผ่น 2 (ปัญหา WSD)
- **ทำเพิ่มตอนไม่มีเครื่อง (ค่ำ 27 พ.ย.):** (1) WindowSizingTests ล้มเพราะอ่าน settings.json จริง (preset Custom เปิด More settings) → เทสต์พับ More settings เอง (2) ยกเลิกตอน 0 หน้า → "Scanning cancelled. Press Scan to try again." (รหัสเดิม YRK-SCN-006) (3) **ตัด progress handler ออกทั้งหมด** (`operation.AsTask()` เปล่าๆ เหมือนสคริปต์ที่ผ่าน 8/8) อ่านหน้าหลังงานจบ (4) คู่มือ th/en: ใส่แนวตั้ง + เครื่อง Wi-Fi ช้าให้ลด 150 dpi/ไดรเวอร์ผู้ผลิต/USB. เทสต์ทั้งชุดผ่าน (ล้ม 0); ห้ามสั่งสแกนจริงเองโดยไม่มี Ken; สคริปต์ทดสอบอยู่ที่ `tools/ScanProbe/winrt-feeder-probe.ps1` (ลบโฟลเดอร์ winrt-fmt-* หลังใช้ เพราะมีภาพเอกสารจริง)
- **Brother DCP-1610W (แท่นกระจก, WIA) 2026-11-28 build d2dee34:** ผ่าน 4 หน้า สี/สี/ขาวดำ/เทา 200 dpi (1700×2338, ขาวดำเป็น CCITT G4 76 KB) เอกสารแนวนอนได้ภาพตะแคงตามปกติของกระจก A4
- **คำสั่งถัดไป (มีเครื่อง):** build แล้วให้ Ken ลอง Toshiba Duplex 3 ครั้ง + Feeder แนวตั้ง 1 ครั้ง ที่ 200 dpi ถ้ายังมี 0x80000019 → ลองโฟลเดอร์ชั่วคราวไม่มีช่องว่าง/STA ตามรายการ "ยังไม่จบ"; ~~Epson ลองหลังติดตั้ง Epson Scan 2 หรือ USB~~ (ไม่มีเครื่องแล้ว 2026-11-28); คู่มือที่แก้ต้อง build ลง Assets/Guide ตามขั้นตอนเดิมก่อนปล่อยรุ่น

## ส่งต่อ (2026-12-01, ปิดแผน 1.2.6)
- **แผนนี้จบแล้ว:** ปล่อย 1.2.6 แล้ว 2026-12-01 (release v1.2.6 บน GitHub, verify ลายเซ็นผ่าน), push ซอร์สแล้ว, หน้าเว็บไทย/อังกฤษ/คู่มือขึ้นออนไลน์และตรวจแล้ว; Ken ลองดาวน์เกรดเป็น 1.2.5 แล้วอัปเดตจริงผ่าน GitHub ได้ปกติ
- ผลทดสอบก่อนปล่อยทั้งหมดอยู่ใน `PROJECT_NOTES.md` หัวข้อ `### 1.2.6`
- **ช่วงถัดไป:** รอความเห็นผู้ใช้ 1–2 สัปดาห์ แล้ววางแผน 1.2.7 (ตรวจทุกฟังก์ชัน 3 ชั้น + เอกสาร/ภาพหน้าจอใหม่ + เตรียมหน้า Store, ไม่มีฟีเจอร์ใหม่) ในแชตใหม่ด้วย plan.md ใหม่; จองชื่อแอปใน Partner Center ตอนเริ่ม 1.2.7
- ข้อเล็กที่เห็นแต่ไม่แก้ใน 1.2.6: หน้าสแกนที่มีแค่จุดเล็กๆ ไม่ขึ้นป้าย Blank (ถูกต้องเมื่อมีรอยปากกาจริง); Narrator อ่านประเภทปุ่มเป็นอังกฤษ; ปุ่มอื่นนอกการ์ดหน้าแรกยังไม่มี HelpText
- worktree/branch เว็บ `claude/elegant-satoshi-6f460f` รวมเข้า main แล้ว ลบได้
