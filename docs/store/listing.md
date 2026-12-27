# หน้า Microsoft Store ของ YRK PDF (ร่าง 2.0.0)

ร่างข้อความสำหรับกรอกใน Partner Center ตรวจกับกฎ Store Policies 7.20 แล้ว (ดู `docs/microsoft-store-research.md` หัวข้อ "ตรวจซ้ำ 2026-12-01")
กฎที่ใช้กับข้อความทั้งหมด: คำอธิบายห้ามมี URL, HTML หรือโค้ด; ห้ามใส่ลิงก์บริจาคในคำอธิบาย; ประกาศภาษาไหนต้องแปลครบภาษานั้น
ก่อนส่งจริงให้ตรวจข้อความอีกรอบเทียบกับฟังก์ชันหลังโค้ดนิ่งและตรวจภาพหน้าจอตาม `plan.md` ของ 2.0.0 ขั้น 4–6

## ข้อมูลพื้นฐาน

| ช่อง | ค่า |
|---|---|
| ชื่อแอป (ที่จอง) | YRK PDF |
| Publisher display name | ชื่อจริงภาษาอังกฤษตามบัญชีบุคคล (ต้องตรงกับ `PublisherDisplayName` ใน manifest) |
| ราคา | ฟรี |
| หมวด | Productivity (หมวดย่อยถ้ามี: เอกสาร) |
| ภาษาที่ประกาศ | ไทย (th-TH), อังกฤษ (en-US) |
| ตลาด | ทุกประเทศ (ค่าเริ่มต้น) |
| Website | https://pdf.yrklab.com/ (อังกฤษ: https://pdf.yrklab.com/en/) |
| Support contact | support@yrklab.com |
| Privacy policy URL | https://pdf.yrklab.com/privacy/ (อังกฤษ: https://pdf.yrklab.com/en/privacy/) — ต้องเปิดได้โดยไม่ล็อกอิน และเป็นฉบับที่รวมรุ่น Store แล้ว |
| ระบบ | Windows 10/11 x64 |
| Short title | YRK PDF |

## ภาษาไทย

### คำอธิบายสั้น (≤ 270 ตัวอักษร)

โปรแกรม PDF ฟรีสำหรับงานเอกสารไทย อ่าน แก้ เซ็น กรอกฟอร์ม จัดหน้า แปลงเป็น Word/Excel อ่านข้อความจากสแกน (OCR ไทย) และเปิดแบบ AutoCAD ได้ ทำงานในเครื่องทั้งหมด ไม่มีโฆษณา ไม่ต้องสมัคร ไม่ติดตามผู้ใช้

### คำอธิบาย

YRK PDF เป็นโปรแกรมอ่านและแก้ไข PDF ฟรี ทำในประเทศไทย ใช้ได้ทุกฟังก์ชันโดยไม่เสียเงิน รวมถึงใช้ในงานธุรกิจ ไม่มีโฆษณา ไม่ต้องมีบัญชี และไม่ติดตามผู้ใช้ เมนูมีทั้งภาษาไทยและอังกฤษ

เอกสารไทยถูกต้อง
พิมพ์ แก้ หรือกรอกข้อความไทยแล้วสระและวรรณยุกต์อยู่ถูกที่ แปลง PDF เป็น Word หรือ Excel โดยซ่อมข้อความไทยที่ PDF หลายไฟล์เก็บไว้ผิด อ่านข้อความจากเอกสารสแกนได้ทั้งไทยและอังกฤษ และประทับ "สำเนาถูกต้อง" ได้ในคลิกเดียว

งานบัญชีและสำนักงาน
ออกใบกำกับภาษีอิเล็กทรอนิกส์ (e-Tax Invoice) เป็น PDF/A-3 พร้อม XML ตามมาตรฐาน ขมธอ. แปลงจำนวนเงินเป็นตัวอักษรไทยและอังกฤษ ใส่ตรายางพร้อมวันที่ไทยทุกหน้าหรือหลายไฟล์พร้อมกัน และทำความสะอาดภาพสแกน

ลายเซ็น
วาดลายเซ็นด้วยเมาส์หรือปากกา เก็บเป็นเส้นคมชัด และลงนามดิจิทัลแบบ PAdES ด้วยใบรับรองใน Windows บัตรสมาร์ตการ์ด USB token หรือไฟล์ .pfx พร้อมตราประทับเวลาได้ ตรวจลายเซ็นในไฟล์ที่ได้รับได้

จัดการเอกสาร
รวม แยก หมุน ลบ และเรียงหน้า ใส่ลายน้ำ หัวกระดาษ ท้ายกระดาษ เลขหน้า ปิดทับข้อมูลลับให้หายจริง ใส่และถอดรหัสผ่าน แก้ไฟล์ที่มีรหัสผ่านโดยรหัสเดิมยังใช้ได้ บันทึกเป็น PDF/A สำหรับเก็บถาวร จับภาพบางส่วนของหน้าไปวางที่อื่น และประมวลผลหลายไฟล์ทีเดียว

สแกนและแบบก่อสร้าง
สแกนจากเครื่องสแกนเป็น PDF ได้ทั้งแบบแผ่นเดียวและถาดป้อนกระดาษ เปิดไฟล์ AutoCAD (.dwg, .dxf) เปิดปิดเลเยอร์ วัดระยะตามมาตราส่วน และเทียบแบบสองฉบับ

ข้อมูลอยู่ในเครื่องของคุณ
เอกสารไม่ถูกส่งออกจากเครื่อง ไม่ถูกส่งให้ AI หรือบริการคลาวด์ โปรแกรมใช้อินเทอร์เน็ตเฉพาะตอนดาวน์โหลดข้อมูล OCR ครั้งแรก ตอนขอตราประทับเวลาหรือข้อมูลตรวจสอบระยะยาวของลายเซ็น (ถ้าเลือก) และเมื่อ Windows ตรวจสถานะใบรับรองของผู้ลงนาม ลิงก์เว็บเปิดในเบราว์เซอร์เมื่อคุณกดเท่านั้น รุ่นจาก Microsoft Store อัปเดตผ่าน Store

ฟังก์ชันเสริม e-Tax และลายเซ็นดิจิทัลทำงานในเครื่องทั้งหมด ไม่บังคับใช้ และโปรแกรมไม่ส่งเลขผู้เสียภาษีหรือกุญแจส่วนตัวออกจากเครื่อง

โปรดทราบ
โปรแกรมให้ใช้ฟรีตามสภาพที่เป็นอยู่ โดยไม่มีการรับประกันใด ๆ ตามสัญญาอนุญาต Apache-2.0 โปรดตรวจผลลัพธ์ทุกครั้งก่อนนำไปใช้หรือส่งต่อ OCR อาจอ่านผิดได้ และไฟล์ที่ปิดทับข้อมูลควรตรวจก่อนส่งต่อ ผลทางกฎหมายของลายเซ็นขึ้นกับวิธีเซ็นและใบรับรองที่ใช้ ฟังก์ชัน e-Tax ไม่ได้รับการรับรองจากกรมสรรพากร ผู้ใช้ต้องตรวจไฟล์และรับผิดชอบการส่งเอง คุณต้องมีสิทธิ์ในเอกสาร รูปลายเซ็น และตรายางที่ใช้กับโปรแกรมนี้ ชื่อและไอคอน YRK PDF ไม่อยู่ในสัญญาอนุญาต ดูสัญญาอนุญาตของส่วนประกอบโอเพนซอร์สได้ในโปรแกรมที่ ช่วยเหลือ ▸ เกี่ยวกับ YRK PDF

### ฟีเจอร์เด่น (≤ 20 ข้อ, ข้อละ ≤ 200 ตัวอักษร)

1. พิมพ์และแก้ข้อความไทยใน PDF ได้ถูกต้อง สระและวรรณยุกต์ไม่ลอย
2. แปลง PDF เป็น Word, Excel, PowerPoint และรูปภาพ ซ่อมข้อความไทยเมื่อแปลงเป็น Word หรือ Excel
3. OCR อ่านข้อความไทยและอังกฤษจากเอกสารสแกน
4. ลายเซ็นมือคมชัดและลายเซ็นดิจิทัล PAdES ด้วยใบรับรอง สมาร์ตการ์ด หรือ USB token
5. ใบกำกับภาษีอิเล็กทรอนิกส์ (e-Tax) เป็น PDF/A-3 พร้อม XML ตามมาตรฐาน
6. ตรายาง "สำเนาถูกต้อง" และตรายางพร้อมวันที่ไทย ใส่ทุกหน้าหรือหลายไฟล์
7. รวม แยก หมุน ลบ และเรียงหน้า
8. ปิดทับข้อมูลลับให้ข้อความใต้กล่องหายจริง
9. ใส่ ถอด และแก้ไฟล์ที่มีรหัสผ่านโดยรหัสเดิมยังใช้ได้
10. กรอกฟอร์ม PDF
11. ลายน้ำ หัวกระดาษ ท้ายกระดาษ และเลขหน้า
12. สแกนจากเครื่องสแกน รองรับถาดป้อนกระดาษและสแกนสองหน้า
13. เปิดแบบ AutoCAD (.dwg, .dxf) เปิดปิดเลเยอร์ วัดระยะ และเทียบแบบ
14. บันทึกเป็น PDF/A สำหรับเก็บถาวร
15. ประมวลผลหลายไฟล์หรือทั้งโฟลเดอร์ในครั้งเดียว
16. เปิดหลายไฟล์เป็นแท็บ โหมดสว่างและมืด
17. เมนูภาษาไทยและอังกฤษ
18. ทำงานในเครื่องทั้งหมด ไม่มีโฆษณา ไม่ต้องสมัคร ไม่ติดตามผู้ใช้
19. จับภาพบางส่วนของหน้า คัดลอกหรือบันทึกเป็นรูปได้

### คำค้น (≤ 7)

PDF ไทย · แก้ไข PDF · เซ็น PDF · OCR ภาษาไทย · e-Tax Invoice · PDF เป็น Word · DWG

### What's new / มีอะไรใหม่ (≤ 1,500 ตัวอักษร ห้ามมี URL)

รุ่นแรกที่เปิดให้ดาวน์โหลดสาธารณะบน Microsoft Store ฟังก์ชันเหมือนรุ่น 1.2.8 ที่แจกทางเว็บไซต์ ไม่มีฟีเจอร์ใหม่ แก้การปิดทับข้อมูลให้ลบค่าช่องกรอกที่ซ้ำกันและคำอธิบายแทนภาพที่ซ่อนอยู่ให้ครบ เครื่องหมายปิดทับอยู่กับหน้าเดิมเมื่อจัดหน้า ค้นหาคำภาษาไทยในหน้าที่ทำ OCR เจอแม่นขึ้น ลิงก์ข้อกฎหมายในโปรแกรมพาไปถึงหัวข้อที่ถูกต้อง ปรับข้อความนโยบายความเป็นส่วนตัว และรุ่นนี้อัปเดตผ่าน Microsoft Store

## English

### Short description (≤ 270 characters)

A free PDF editor made for Thai documents. Read, edit, sign, fill in forms, organise pages, convert to Word or Excel, recognise scanned Thai text (OCR) and open AutoCAD drawings. Works on your computer only. No ads, no account, no tracking.

### Description

YRK PDF is a free PDF reader and editor made in Thailand. Every feature is free, also for business use. There are no ads, no account and no tracking. The interface is in Thai and English.

Thai documents done right
Thai text is shaped correctly when you type, edit or fill in forms. PDF to Word and Excel repairs Thai text that many PDFs store badly. OCR reads Thai and English scans, and the Thai "certified true copy" stamp takes one click.

Office and accounting work
Create Thai e-Tax Invoices as PDF/A-3 with the ETDA XML inside. Write amounts in words in Thai and English. Add rubber stamps with the Thai date to every page or to many files at once, and clean up scans.

Signing
Draw a handwritten signature that stays sharp, and sign digitally (PAdES) with Windows certificates, smart cards, USB tokens or .pfx files, with an optional trusted timestamp. Check the signatures in files you receive.

Page and document tools
Merge, split, rotate, delete and reorder pages. Add watermarks, headers, footers and page numbers. Redact sensitive content so it is really removed. Add or remove passwords, and edit password-protected files while keeping the same passwords. Save as PDF/A for archiving, copy part of a page as a picture, and process many files in one go.

Scanning and drawings
Scan to PDF from a flatbed or a document feeder, single or double-sided. Open AutoCAD drawings (.dwg, .dxf), switch layers, measure at scale and compare revisions.

Your documents stay on your computer
Documents never leave your computer and are never sent to AI or cloud services. The app uses the internet only to download OCR data the first time it is needed, for an optional signing timestamp or long-term validation data, and when Windows checks whether a signer's certificate was revoked. Web links open in your browser only when you click them. The Microsoft Store version is updated through the Store.

The optional e-Tax and digital signature features run entirely on your computer. They are never required, and the app never sends tax IDs or private keys anywhere.

Please note
The app is free and provided "as is", without warranty of any kind, under the Apache License 2.0. Check the result before you rely on it or share it: OCR can misread text, and redacted files should be checked before you send them. The legal effect of a signature depends on the signing method and certificate used. The e-Tax feature is not certified by the Thai Revenue Department; you must check the file and are responsible for submitting it yourself. You are responsible for having the rights to the documents, signatures and stamps you use with this program. The YRK PDF name and icon are not covered by the license. The licenses of open-source components are in the app under Help ▸ About YRK PDF.

### Product features (≤ 20, ≤ 200 characters each)

1. Type and edit Thai text in PDFs with correctly placed vowels and tone marks
2. Convert PDF to Word, Excel, PowerPoint and images. Thai text repair is available for Word and Excel
3. OCR for Thai and English scanned documents
4. Sharp handwritten signatures and PAdES digital signatures with certificates, smart cards or USB tokens
5. Thai e-Tax Invoices as PDF/A-3 with the standard XML inside
6. "Certified true copy" and dated rubber stamps on every page or many files
7. Merge, split, rotate, delete and reorder pages
8. Redaction that really removes the text under the box
9. Add or remove passwords, and edit protected files keeping the same passwords
10. Fill in PDF forms
11. Watermarks, headers, footers and page numbers
12. Scan to PDF, including document feeders and double-sided scanning
13. Open AutoCAD drawings (.dwg, .dxf), switch layers, measure and compare revisions
14. Save as PDF/A for archiving
15. Process many files or a whole folder at once
16. Tabs for multiple files, light and dark mode
17. Thai and English interface
18. Works offline on your computer: no ads, no account, no tracking
19. Copy or save part of a page as a picture (Snapshot)

### Search terms (≤ 7)

PDF editor · Thai PDF · sign PDF · Thai OCR · e-Tax Invoice · PDF to Word · DWG viewer

### What's new / มีอะไรใหม่ (≤ 1,500 ตัวอักษร ห้ามมี URL)

This is the first public release on the Microsoft Store. It has the same functions as version 1.2.8 distributed through our website, with no new features. Redaction now also removes repeated form field values and hidden alternate text, and redaction marks stay with their page when you rearrange pages. Searching for Thai words on OCR pages is more accurate, and legal links in the app now open the right section of the guide. We updated the privacy policy wording. This version receives updates through the Microsoft Store.

## ภาพหน้าจอที่ต้องถ่าย (ตาม plan.md ของ 2.0.0 ขั้น 4–6)

PNG, 1920×1080 (ไม่ต่ำกว่า 1366×768), ภาษาละ 6–8 ภาพ, ไม่มีโลโก้หรือข้อความโฆษณาบนภาพ, ของสำคัญอยู่ 2/3 บน, ข้อมูลสมมติเท่านั้น, คำบรรยาย ≤ 200 ตัวอักษร

1. หน้าแรก (การ์ดเครื่องมือ + ไฟล์ล่าสุด) — โหมดสว่าง
2. เอกสารไทยพร้อมข้อความที่พิมพ์เพิ่ม
3. วาดลายเซ็น / วางลายเซ็นบนเอกสาร
4. ลงนามดิจิทัลและแผงตรวจลายเซ็น
5. ใบกำกับภาษี e-Tax
6. แปลงเป็น Word (กล่องตัวเลือก + ผลใน Word ข้างกัน ถ้าไม่ผิดกฎเรื่องแอปอื่น ไม่งั้นใช้แค่กล่องตัวเลือก)
7. แบบ AutoCAD พร้อมการวัดระยะ
8. หน้าแรกโหมดมืด

**ถ่ายแล้ว 2026-12-12** จากโค้ดล็อก `0298d73` (หน้าแรกจาก `40aa299` หน้าตาเหมือนกัน): `docs/store/img/th` (8 ภาพ) และ `docs/store/img/en` (7 ภาพ ไม่มี e-Tax เพราะใบกำกับเป็นภาษาไทย) ขนาด 1600×900 เลขหน้าชื่อไฟล์ตรงกับรายการข้างบน ใบรับรอง ชื่อ และเลขผู้เสียภาษีเป็นข้อมูลสมมติ

**ภาพแบบ A (2026-12-17):** ภาพเดิมวางบนพื้นสีแบรนด์ ไม่มีข้อความหรือโลโก้เพิ่ม สร้างด้วย `tools\StoreArt\render.ps1` ไปที่ `docs/store/img/framed/{th,en}` และ `docs/store/img/hero-1920.png` (Super hero art หน้าไทย) และ `hero-1920-en.png` (หน้าอังกฤษ ใช้ภาพจาก `img/en`); ข้อความใช้ช่อง caption ของแต่ละภาพ:

| ภาพ | Caption ไทย | Caption English |
|---|---|---|
| 1 | หน้าแรกรวมเครื่องมือ PDF ที่ใช้บ่อย ค้นหาเครื่องมือได้ และเปิดไฟล์ล่าสุดได้ทันที | Start screen with your most-used PDF tools, tool search and recent files |
| 2 | พิมพ์และแก้ข้อความไทยบน PDF สระและวรรณยุกต์อยู่ถูกที่ | Type and edit Thai text on PDFs with vowels and tone marks in the right place |
| 3 | วาดหรือวางลายเซ็นบนเอกสาร | Draw or place your signature on a document |
| 4 | ลงนามดิจิทัลด้วย Digital ID และตรวจลายเซ็นในแผงด้านข้าง | Sign with a Digital ID and check signatures in the side panel |
| 5 | สร้างใบกำกับภาษี e-Tax Invoice | Create e-Tax invoices (Thai) |
| 6 | ส่งออก PDF เป็น Word, Excel, PowerPoint, รูปภาพ หรือข้อความ | Export PDFs to Word, Excel, PowerPoint, images or plain text |
| 7 | เปิดแบบ AutoCAD (DWG, DXF) และวัดระยะได้โดยไม่ต้องมี AutoCAD | Open AutoCAD drawings (DWG, DXF) and measure them without AutoCAD |
| 8 | โหมดมืดสำหรับการทำงานตอนกลางคืน | Dark mode for late-night work |

ภาพ en ไม่มีข้อ 5 จึงใช้ caption ข้อ 6–8 ตามชื่อไฟล์

ภาพเสริม: ไอคอน 1:1 300×300 (`docs/store/img/icon-300.png`), Super hero art 16:9 1920×1080 ไม่มีข้อความ (ไม่บังคับ)

## Age rating (IARC)

คำตอบที่คาดไว้: หมวด "แอปทั่วไป/Productivity" ไม่มีความรุนแรง เนื้อหาทางเพศ ภาษาหยาบ การพนัน หรือการซื้อในแอป; **ไม่มีการสื่อสารระหว่างผู้ใช้ และไม่มีเนื้อหาจากผู้ใช้ที่แชร์ต่อ**; ไม่แชร์ตำแหน่งผู้ใช้; ไม่มีการซื้อดิจิทัล (การสนับสนุนอยู่บนเว็บไซต์ภายนอก) → คาดว่าได้เรตทุกวัย; Ken ตอบตามคำถามจริงในแบบสอบถาม

## ช่องทางสนับสนุนภายนอก (10.8.2)

- รุ่น Store ไม่มีหน้าต่างจ่ายเงินในแอป ปุ่มสนับสนุนเปิด `pdf.yrklab.com/#support` ในเบราว์เซอร์ (ขั้น 2)
- ผู้สนับสนุนไม่ได้อะไรตอบแทน (ไม่มีฟีเจอร์ปลดล็อก) จึงไม่ต้องใช้ระบบซื้อในแอปของ Microsoft
- **ไม่ติ๊ก** "This product allows users to make purchases, but does not use the Microsoft Store commerce system" (ตัดสินใจ 2026-12-17): ถ้าติ๊ก Store จะขึ้นป้าย "Offers in-app purchases" ทั้งที่รุ่น Store ไม่มีการจ่ายเงินในแอป ปุ่มสนับสนุนแค่เปิดเว็บ; อธิบายใน certification notes ด้านล่างแทน

## รุ่น 2.1.0 (ส่งแล้ว 2026-12-27, Submission 6, รอตรวจ)

### มีอะไรใหม่ (ไทย)

วัดแบบสะดวกขึ้น: ตั้งจุดอ้างอิง (0,0) แล้วดู X, Y และระยะตรงถึงเมาส์ ดูดเข้าจุดตัดของเส้น และเมื่อวัดระยะทางจะดูดเข้าแนวตั้งฉากหรือขนานกับเส้นในแบบ แทรกหน้าว่างต่อจากหน้าที่เลือกได้ ไฟล์จาก Illustrator ที่บันทึกหลังลบหน้าหรือแก้เนื้อหาจะไม่เก็บข้อมูลแก้ไขชุดเดิมของ Illustrator ซึ่งยังมีเนื้อหาที่ลบ โดยโปรแกรมเตือนก่อนบันทึกทับไฟล์ .ai หน้าต่างเกี่ยวกับ YRK PDF แบ่งเป็นแท็บและเลือกอ่านใบอนุญาตได้ทีละฉบับ แก้การวัดที่อาจใช้สเกลของหน้าอื่นหลังย้าย หมุน หรือลบหน้า เตือนเมื่อรวมไฟล์ที่มีจุดทำเครื่องหมายลบข้อมูลแต่ยังไม่ได้ลบจริง และอัปเดต PDFium เป็นรุ่น 162

### What's new (English)

Measuring drawings: set a reference point (0,0) and see X, Y and the straight distance to the cursor. Snap catches intersections, and when you measure a distance it also snaps to perpendicular or parallel to a line of the drawing. Insert a blank page after the selected page. Files from Illustrator that you save after deleting pages or changing content no longer keep Illustrator's own editing data, which still had the removed content; the app warns you before it overwrites an .ai file. The About window has tabs, and you can read each license text. Fixed: measuring could use the scale of another page after pages were moved, rotated or deleted. Combining files warns you about areas marked for redaction that are not applied yet. PDFium is updated to version 162.

### Notes for certification (แทนย่อหน้า "This is the first public submission…" ในชุดด้านล่าง)

```
This package (2.1.0.0) is a feature update to 2.0.2.0. It adds a reference point and more snapping to the measuring tools, inserting a blank page, and a tabbed About window. It adds no new capabilities, network access or file type associations. The PDF engine (PDFium) is updated to 162.0.8230.
```

## รุ่น 2.0.2 (ส่งและเผยแพร่ 2026-12-23)

**วิดีโอและภาพใหญ่ (วิดีโอใส่ครั้งแรก ภาพใหญ่เปลี่ยนใหม่):** ไฟล์อยู่นอก repo ในโฟลเดอร์โปรเจกต์วิดีโอ (`out/store`): `trailer-{th,en}.mp4` (35.6 วินาที 1920×1080 ตัดจาก `Main.mp4` / `MainPremiumEn.mp4` โดยเอาฉากท้ายที่ชวนโหลดจากเว็บออก), `thumb-{th,en}.png`, `hero-{th,en}.png` + `.html` ต้นแบบ; ตั้ง trailer ให้เล่นบนสุดของหน้า Store ทั้งสองภาษา

- Caption ภาพปก: "YRK PDF โปรแกรม PDF ฟรีและโอเพนซอร์ส สำหรับงานเอกสารไทย" / "YRK PDF: free, open-source PDF app for Windows"
- ภาพใหญ่ใหม่แทน `hero-1920.png` / `hero-1920-en.png` เพราะข้อกำหนดห้ามมีชื่อโปรแกรมในภาพ แต่ชุดเดิมมี "YRK PDF" บนแถบหน้าต่าง (Partner Center ยังแสดงชื่อไฟล์เดิม แต่เนื้อภาพเป็นภาพใหม่)

### มีอะไรใหม่ (ไทย)

รุ่นแก้ไขข้อผิดพลาด ไม่มีฟีเจอร์ใหม่ แนะนำให้ทุกคนอัปเดต ในรุ่นก่อน เมื่อลบหน้า แก้ข้อความ ลบรูปหรือความคิดเห็น หรือเปลี่ยนค่าในฟอร์มแล้วบันทึก เนื้อหาเดิมอาจยังอยู่ภายในไฟล์และกู้คืนได้ รุ่นนี้เอาเนื้อหาเดิมออกเมื่อบันทึก และเตือนถ้าตรวจบางหน้าไม่ได้ ส่วนไฟล์ที่บันทึกด้วยรุ่นก่อน ควรทำใหม่จากต้นฉบับ หรือเลือกทุกหน้าแล้วใช้ "แยกหน้าออก" ก่อนส่งให้ผู้อื่น ไฟล์ที่มีลายเซ็นดิจิทัลยังเก็บเนื้อหาเดิมไว้เพื่อรักษาลายเซ็น และโปรแกรมจะเตือน โปรแกรมอื่นอาจแสดงว่าลายเซ็นไม่ถูกต้องหลังลบหน้า การลบข้อมูลถาวรครบขึ้นในไฟล์โครงสร้างพิเศษ ช่องฟอร์มอ่านง่ายในโหมดมืด และอัปเดต PDFium เพื่อความปลอดภัย

### What's new (English)

This release fixes issues and adds no new features. We recommend it for everyone. In earlier versions, after you deleted pages, edited text, deleted pictures or comments, or changed form values and saved, the old content could still be inside the file and could be recovered. This version takes the old content out when you save, and warns you if some pages cannot be checked. For files saved with earlier versions, make them again from the original, or select all pages and use Extract pages, before sending them to someone else. Files with digital signatures still keep the old content so the signatures are preserved, and the app warns you; other programs may show the signatures as invalid after pages are deleted. Redaction is more complete in files with unusual structures, form fields are easy to read in dark mode, and PDFium is updated for security.

### Notes for certification (แทนย่อหน้า "This is the first public submission…" ในชุดด้านล่าง)

```
This package (2.0.2.0) is a bug-fix update to 2.0.1.0. There are no new features. Saving a PDF now takes deleted or replaced content out of the file and warns when some content may remain. The PDF engine (PDFium) is updated to 161.0.8218.
```

## รุ่น 2.0.1 (ส่ง 2026-12-19)

### มีอะไรใหม่ (ไทย)

รุ่นแก้ไขข้อผิดพลาด ไม่มีฟีเจอร์ใหม่ ข้อความไทยที่เพิ่มในโปรแกรมและที่กรอกในช่องฟอร์มคัดลอกและค้นหาได้โดยไม่มีช่องว่างแทรกกลางคำ (ไฟล์ที่สร้างด้วยรุ่นก่อนต้องเพิ่มข้อความนั้นใหม่) เลือกข้อความไทยไม่ตัดสระหรือวรรณยุกต์ หน้าต่างสแกนเปิดได้เร็วขึ้นเมื่อเครื่องสแกนเครือข่ายที่เคยใช้ไม่พร้อมใช้งาน และจำเครื่องที่สแกนสำเร็จล่าสุด เมื่อเลือกแนวกระดาษอัตโนมัติ ไฟล์ที่มีทั้งหน้าตั้งและหน้านอนจะพิมพ์แต่ละหน้าตามแนวของหน้านั้น ปิดทับข้อมูลได้ครบขึ้นในไฟล์ที่มีโครงสร้างพิเศษ ตั้ง YRK PDF เป็นโปรแกรมเปิดไฟล์ .pdf .dwg .dxf และ .ai ได้ คู่มือ PDF มีบุ๊กมาร์ก ออกจากโหมด Snapshot ด้วย Esc ได้ และนโยบายความเป็นส่วนตัวเพิ่มหัวข้อเมื่อคุณส่งอีเมลถึงเรา

### What's new (English)

This release fixes bugs and adds no new features. Thai text added in the app or typed into form fields now copies and searches without spaces inserted within words (text in files made with earlier versions must be added again). Selecting Thai text no longer separates vowels or tone marks. The scan window opens faster when a previously used network scanner is unavailable, and it remembers the last scanner that scanned successfully. With automatic paper orientation selected, files with both portrait and landscape pages print each page in its own orientation. Redaction is more complete in files with unusual structures. You can now set YRK PDF as the app for .pdf, .dwg, .dxf and .ai files. The PDF guide has bookmarks, Esc leaves Snapshot mode, and the privacy policy has a new section about emailing us.

### Notes for certification (แทนย่อหน้า "This is the first public submission…" ในชุดด้านล่าง)

```
This package (2.0.1.0) is a bug-fix update to 2.0.0.0. There are no new features. It adds file type associations (.pdf, .dwg, .dxf, .ai) so users can choose YRK PDF in Default apps or Open with.
```

## Certification notes (ภาษาอังกฤษ ใส่ในช่อง Notes for certification)

```
YRK PDF is a free desktop PDF reader and editor (WPF, packaged as MSIX with runFullTrust).

Full trust: the app uses PDFium, Tesseract OCR and Windows scanner, printer and certificate APIs, which need a full-trust desktop process. It installs no drivers or services and runs no code downloaded at run time. It downloads only Tesseract OCR data (language and page orientation), after the user confirms.

Updates: this package has no self-updater. Updates come only from the Microsoft Store.

This is the first public submission. An earlier package, 1.2.8.0, was published to a private audience only. This package (2.0.0.0) has the same functions plus fixes for search and redaction that 1.2.8.0 does not contain. Please certify this package; there are no new features.

How to test without an account or personal data:
1. Start the app and open any PDF with File > Open.
2. Add text, draw a signature, rotate or delete pages, then save. Reopen the file to see the changes.
3. File > Export > Word converts the PDF to .docx on this computer.

Optional features, not needed for the main functions:
- Thai e-Tax Invoice: the user may type a tax ID to create an invoice PDF on their own computer. Nothing is sent anywhere.
- Digital signatures: use certificates in Windows, smart cards, USB tokens or a .pfx file the user chooses. The app never sends private keys anywhere.
- If the user selects a timestamp or long-term validation when signing, the app contacts the timestamp server or certificate authority. When a signed PDF is opened, Windows may check whether the certificate was revoked. The document is never sent.

Donations: no in-app purchases; donating unlocks nothing. The Support menu item only opens our website (pdf.yrklab.com/#support) in the browser, where voluntary donations go through Ko-fi, GitHub Sponsors or a Thai PromptPay QR code.

Privacy: no account, analytics, ads or tracking. Privacy policy: https://pdf.yrklab.com/en/privacy/
Support: support@yrklab.com
```

## ข้อความที่กรอกเพิ่มใน Partner Center (2026-12-14)

ฉบับภาษาไทยของ Copyright และ Additional license terms ใส่ความหมายเดียวกัน; Short title ทั้งสองภาษาคือ `YRK PDF`

**เหตุผลที่ใช้ runFullTrust (≤ 500 ตัวอักษร)**

```
YRK PDF is a WPF (.NET, x64) desktop app packaged as MSIX, so it must run as a full-trust process. It uses the bundled native PDFium and Tesseract OCR libraries, opens and saves files the user chooses, and uses Windows scanner, printer and certificate/smart card APIs. It runs as a normal user, installs no drivers or services, has no self-updater and runs no downloaded code. It downloads only OCR data files after the user confirms. Documents are never uploaded.
```

**Copyright**

```
Copyright 2026 Yannakorn Rujikornsupavit. The YRK, YRK LAB and YRK PDF names and the YRK PDF icon are not covered by the open-source license.
```

**Additional license terms**

```
YRK PDF is open-source software licensed under the Apache License, Version 2.0. The full license text and third-party notices are in the app under Help > About YRK PDF.
```

## เตรียมคำตอบถ้าผู้ตรวจถาม

- **10.8.3 (ข้อมูลการเงิน, บัญชีบุคคล):** ฟังก์ชันหลักคืออ่าน/แก้ PDF ใช้ได้ครบโดยไม่ต้องใส่เลขผู้เสียภาษีหรือใช้กุญแจส่วนตัว; e-Tax และลายเซ็นดิจิทัลเป็นฟีเจอร์เสริมที่ผู้ใช้เลือกเอง ทำงานในเครื่อง ไม่มีการเก็บหรือส่งข้อมูลออก; ถ้ายังไม่ผ่าน ทางเลือกคือ (1) ปิด e-Tax ในรุ่น Store หรือ (2) เปลี่ยนเป็นบัญชีบริษัท — ต้องให้ Ken ตัดสินใจ
- **10.14 (ประเภทบัญชี):** ผู้พัฒนาคนเดียว ไม่ใช่บริษัท ไม่มีรายได้จากแอป; publisher เป็นชื่อจริง "YRK LAB" เป็นชื่อแบรนด์ส่วนตัว ไม่ใช่นิติบุคคล
- **10.8.2 (การบริจาค):** ไม่มีการจ่ายเงินในแอป ปุ่มเปิดเว็บไซต์เท่านั้น ผู้บริจาคไม่ได้รับสิ่งตอบแทน
- **10.2.2 (โค้ดที่ดาวน์โหลด):** ไฟล์ภาษา OCR เป็นข้อมูล ไม่ใช่โค้ด
