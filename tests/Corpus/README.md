# ชุด PDF สังเคราะห์สำหรับขั้น 3

สร้าง PDF ทุกไฟล์จากโค้ดขณะรันใน temp เฉพาะของเทสต์ แล้วลบเมื่อจบ ไม่มี PDF ภายนอก ไม่มีเอกสารส่วนตัว และไม่มีไฟล์ PDF ที่ต้อง commit (รวมถึง 500 หน้า)

| ชื่อตัวอย่าง | ที่มา / ตัวสร้าง |
|---|---|
| scan | `CorpusPdfFactory`: สร้างภาพเทารายเส้น 600×840 พิกเซล วางเต็มหน้า A4 ไม่มีข้อความ/OCR |
| word-like | รวม report/table/report จาก `TestPdfFactory` เป็น 3 หน้า มีข้อความและตาราง เพิ่มหัวเรื่องด้วยฟอนต์ฝัง; จำลองเอกสารสำนักงาน ไม่ได้ส่งออกจาก Word จริง |
| signed | report ที่สร้างเอง เซ็นด้วย `DigitalIdFactory.CreateSelfSigned` และ `PdfSigner` แบบเทสต์ลายเซ็นเดิม; กุญแจอยู่ในหน่วยความจำ ตรวจแบบออฟไลน์ |
| password | report ที่สร้างเอง เข้ารหัส AESV2 revision 4 ด้วย `ProtectedPdfFactory.Legacy`; รหัสทดสอบ `corpus-open` / `corpus-owner` |
| mixed-pages | `CorpusPdfFactory`: 4 ขนาดหน้า หมุน 0/90/180/270 องศา |
| thai | หน้าว่างสร้างเอง เพิ่มข้อความไทยที่มีสระ/วรรณยุกต์ด้วย `TextShaper` / `PdfTextWriter` พร้อมฟอนต์ฝัง |
| form | `TestPdfFactory.CreateFormPdf`: AcroForm ช่องข้อความ ช่องเลือก และช่องอ่านอย่างเดียว |
| large-500 | `CorpusPdfFactory`: 500 หน้าข้อความสร้างตอนรันเท่านั้น |

ตัวสร้าง เนื้อหา และภาพสร้างเอง ใช้ได้ตามสัญญา Apache-2.0 ของโปรเจกต์ ฟอนต์ Sarabun ใช้จากชุดที่มีอยู่ในโปรเจกต์และคงสัญญา SIL Open Font License เดิม (ไม่ได้เพิ่มหรือดาวน์โหลดฟอนต์ใหม่) **ห้ามใส่ไฟล์ของผู้ใช้หรือไฟล์ที่ไม่รู้ที่มา**

Round-trip ใช้ `PdfiumEngine` / `IPdfDocument.SaveAsync` เทียบจำนวนหน้า ขนาดที่แสดง กล่องหน้า การหมุน และข้อความทุกหน้า (ไทยต้องตรงทุกตัว) ตรวจค่าฟอร์มและลายเซ็นก่อน/หลังด้วย การบันทึกลายเซ็นเป็น incremental save ตาม API ของโปรแกรม ไม่ใช้การเขียนใหม่ด้วยตัวสร้าง corpus

## วิธีรัน (PowerShell จากโฟลเดอร์โปรเจกต์)

```powershell
dotnet test tests/Yrk.PdfStudio.Core.Tests '-p:OutDir=D:/Software Project/YRK-PDF/bin/b3-test/' --filter 'FullyQualifiedName~Corpus'
$env:YRK_CORPUS_LARGE = '1' # เลือกใช้เฉพาะ round-trip 500 หน้า
$env:YRK_PERF = '1'         # เปิด benchmark และ round-trip 500 หน้า
dotnet test tests/Yrk.PdfStudio.Core.Tests '-p:OutDir=D:/Software Project/YRK-PDF/bin/b3-test/' --filter 'FullyQualifiedName~Corpus' --logger 'console;verbosity=normal'
Remove-Item Env:YRK_PERF, Env:YRK_CORPUS_LARGE -ErrorAction SilentlyContinue
```

500 หน้าซ่อนหลัง env เพื่อให้ชุดปกติเร็ว Benchmark วัดเปิดไฟล์, render หน้าแรกกว้าง 800 px, ค้นหาทุกหน้า และบันทึกแยกกันด้วย Stopwatch หลัง warm-up 1 รอบ ใช้ค่ากลาง 3 รอบ เปิดเอกสารใหม่ทุกรอบ (cache ของระบบไฟล์ยังอุ่น) ไม่รวมเวลาสร้างตัวอย่าง/ตรวจผล/ลบไฟล์ ผล JSON อยู่ `tests/Corpus/perf-results/perf-yyyyMMdd-HHmmss.json` ซึ่ง Git ignore ไว้ มีเวลา UTC จำนวนหน้า ขนาดไฟล์ .NET/architecture และชื่อเครื่องสมมติ `anonymous-local` ไม่มีชื่อผู้ใช้ ชื่อเครื่องจริง หรือ path ส่วนตัว ผลเป็น baseline สำหรับเปรียบเทียบบนสภาพแวดล้อมเดียวกัน ไม่ใช่เกณฑ์เวลา pass/fail

All PDF documents, raster content and document text in this corpus are generated locally by the test code, with no external PDF downloads or user documents. Original generators and content are covered by the project's Apache-2.0 license; the already bundled Sarabun font retains its SIL Open Font License. Never add user files or material of unknown provenance. Generated PDFs are temporary, including the opt-in 500-page document. Set `YRK_PERF=1` for one warm-up and three measured rounds per sample; medians and anonymous runtime metadata are written to the ignored `perf-results` directory. Search timings cover all pages and render timings cover the first page at 800 pixels wide.

ผลรอบแรกและข้อสังเกต: [BASELINE.md](BASELINE.md)

## ชุดเทสต์ฟังก์ชันบนไฟล์ corpus (ขั้น 4 ของ 1.2.7)

`CorpusFunctionRoundTripTests` เปิดไฟล์ corpus → ใช้ฟังก์ชันของ Core → บันทึก → เปิดใหม่ → เทียบผล ฟังก์ชันที่วางบนหน้า (ข้อความ ลายน้ำ ภาพ/ตรา ปิดทับ ลายเซ็นที่เห็นได้ ความเห็น) ตรวจจากภาพที่ render ว่าพิกเซลเปลี่ยนเฉพาะตรงตำแหน่งที่วาง ไม่ได้ดูแค่โครงสร้าง PDF เทสต์ที่ถูก Skip ด้วยรหัส B-xxx คือบั๊กของโปรแกรมที่จดไว้ใน `docs/audit/findings.md` รันด้วยคำสั่งเดียวกับด้านบน เปลี่ยน filter เป็น `FullyQualifiedName~CorpusFunctionRoundTrip`
