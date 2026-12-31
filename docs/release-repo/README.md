# YRK PDF

(เดิมชื่อ YRK Easy PDF / formerly YRK Easy PDF)

โปรแกรม PDF ฟรีสำหรับ Windows ทำในประเทศไทย อ่าน กรอกฟอร์ม แก้ข้อความ เซ็นชื่อ จัดการหน้า แปลง PDF เป็น Word / Excel / PowerPoint
อ่านข้อความจากภาพสแกน (OCR ภาษาไทยและอังกฤษ) จับภาพบางส่วนของหน้า และเปิดแบบ AutoCAD (DWG/DXF) ได้ในโปรแกรมเดียว
มีเครื่องมือสำหรับงานบัญชี: ออกใบกำกับภาษีอิเล็กทรอนิกส์ (e-Tax Invoice) จำนวนเงินเป็นตัวหนังสือ ตรายางพร้อมวันที่ พ.ศ. และจัดหน้าสแกน
ฟรีทุกความสามารถ ใช้ในบริษัทได้ ไม่มีโฆษณา ไม่ต้องสมัครบัญชี เอกสารอยู่ในเครื่องของคุณ ไม่ถูกส่งให้ AI หรือคลาวด์

A free PDF program for Windows, made in Thailand: read, fill in, edit and sign PDFs, organise pages, convert
PDF to Word, Excel and PowerPoint, recognise scanned text (Thai and English), copy part of a page as a picture
and open AutoCAD drawings. For
accounting work it makes e-Tax Invoices, writes amounts in words, stamps documents with the Thai date and
cleans up scans. Every feature is free, also for business use. No ads, no account; documents stay on your computer and are never
sent to an AI or cloud service.

## ดาวน์โหลด / Download

**[pdf.yrklab.com](https://pdf.yrklab.com/)**, or the
newest file under [Releases](https://github.com/YR-KEN426/yrk-easy-pdf-release/releases/latest):

- `YRK.EasyPdf-win-Setup.exe`: ตัวติดตั้ง แนะนำสำหรับคนทั่วไป อัปเดตตัวเองได้ / installer, updates itself
- `YRK.EasyPdf-win-Portable.zip`: ไม่ต้องติดตั้ง แตกไฟล์แล้วใช้ได้เลย / portable, no installation

หรือติดตั้งไฟล์ตัวติดตั้งเดียวกันด้วย winget พิมพ์คำสั่งนี้ใน Terminal หรือ PowerShell / or install the same installer with winget, in Terminal or PowerShell:

```powershell
winget install yrkpdf --source winget
```

Windows 10 หรือ 11 แบบ 64 บิต / Windows 10 or 11, 64-bit.

- [Microsoft Store](https://apps.microsoft.com/detail/9NSVPM7NG1QW): ติดตั้งผ่าน Store ไม่มีคำเตือน SmartScreen Store อัปเดตให้เอง / install from the Store, no SmartScreen warning, the Store keeps it updated
- [รุ่นเว็บ / Web version](https://pdfweb.yrklab.com/): ใช้ในเบราว์เซอร์ ไม่ต้องติดตั้ง ไม่อัปโหลดไฟล์ เครื่องมือน้อยกว่าโปรแกรม / runs in the browser, no installation, files are not uploaded, fewer tools than the program

## What this repository is

This repository holds the **releases** (installer, portable zip and the signed update feed that
installed copies check) and the download website. Every update package is signed with YRK's own update
key, and the program refuses an update whose signature does not match. The source code is at
[YR-KEN426/YRK-PDF](https://github.com/YR-KEN426/YRK-PDF) (Apache License 2.0).

## แจ้งปัญหาและความคิดเห็น / Feedback

- [Issues](https://github.com/YR-KEN426/YRK-PDF/issues/new/choose): แจ้งปัญหาหรือเสนอความคิด
  (เป็นข้อมูลสาธารณะ อย่าแนบเอกสารที่มีข้อมูลส่วนตัว) / bug reports and ideas (public: do not attach private documents)
- [แบบฟอร์มความคิดเห็น / Feedback form](https://docs.google.com/forms/d/e/1FAIpQLSd-H6KQaZ6cZFB6L73aECFCWo84fS7jO5z4AyMol7P8mzGuJQ/viewform)
  (ไม่ต้องล็อกอิน / no sign-in) หรืออีเมล / or email support@yrklab.com
- ช่องโหว่ด้านความปลอดภัย แจ้งแบบส่วนตัว / security problems, privately:
  [Report a vulnerability](https://github.com/YR-KEN426/YRK-PDF/security/advisories/new)
  or support@yrklab.com

## ข้อควรรู้ก่อนใช้ / Before you rely on it

- YRK PDF ให้ใช้ฟรีตามสภาพที่เป็นอยู่ (as is) โดยไม่มีการรับประกันใด ๆ ตามสัญญาอนุญาต Apache-2.0 โปรดตรวจผลลัพธ์ทุกครั้งก่อนนำไปใช้หรือส่งต่อ โดยเฉพาะผล OCR และไฟล์ที่ปิดทับข้อมูล
- ผลทางกฎหมายของลายเซ็นขึ้นกับวิธีเซ็นและใบรับรองที่ใช้ ถามผู้รับก่อนว่ายอมรับลายเซ็นแบบใด
- e-Tax: ไม่ได้รับการรับรองจากกรมสรรพากร และยังไม่เคยทดสอบส่งจริง ผู้ใช้ต้องตรวจไฟล์และรับผิดชอบการส่งเอง
- คุณต้องมีสิทธิ์ในเอกสาร รูปลายเซ็น และตรายางที่ใช้กับโปรแกรมนี้
- ชื่อ YRK, YRK LAB, YRK PDF และไอคอน ไม่อยู่ในสัญญาอนุญาต รุ่นที่ดัดแปลงต้องใช้ชื่อและไอคอนของตัวเอง ดาวน์โหลดรุ่นทางการจาก pdf.yrklab.com หรือ Microsoft Store เท่านั้น ส่วนรุ่นเว็บทางการอยู่ที่ pdfweb.yrklab.com

English:

- YRK PDF is free and provided "as is", without warranty of any kind, under the Apache License 2.0. Check the result before you rely on it or share it, above all OCR text and redacted files.
- The legal effect of a signature depends on the signing method and certificate used. Ask the recipient which signatures they accept.
- e-Tax: not certified by the Revenue Department and never tested by actually submitting. You must check the file and are responsible for submitting it yourself.
- You are responsible for having the rights to the documents, signatures and stamps you use with this program.
- The names YRK, YRK LAB, YRK PDF and the icon are not covered by the license; modified versions must use their own name and icon. Get official releases only from pdf.yrklab.com or the Microsoft Store. The official web version is at pdfweb.yrklab.com.

[License](https://github.com/YR-KEN426/YRK-PDF/blob/main/LICENSE) ·
[Third-party notices](https://github.com/YR-KEN426/YRK-PDF/blob/main/THIRD-PARTY-NOTICES.md) ·
[นโยบายความเป็นส่วนตัว](https://pdf.yrklab.com/privacy/) / [Privacy policy](https://pdf.yrklab.com/en/privacy/)

## สนับสนุนผู้พัฒนา / Support

YRK PDF ฟรีสำหรับทุกคน รวมถึงใช้ในบริษัท และจะฟรีทุกความสามารถต่อไป ถ้าโปรแกรมช่วยให้งานของคุณง่ายขึ้น
สนับสนุนการพัฒนาได้ที่ [Ko-fi](https://ko-fi.com/yrklab) / [GitHub Sponsors](https://github.com/sponsors/YR-KEN426)
การสนับสนุนเป็นการขอบคุณ ไม่ใช่การซื้อ ไม่ได้ปลดล็อกฟีเจอร์หรือได้สิทธิ์พิเศษ เงินช่วยเรื่องเวลาพัฒนาและค่าใช้จ่ายประจำ เช่น ค่าโดเมน ส่วนแพลตฟอร์มอื่นเป็นเป้าหมายร่วมที่ยังไม่มีกำหนดเวลา

YRK PDF is free for everyone, including businesses, and will stay that way. If it saves you time, you can
support its development through [Ko-fi](https://ko-fi.com/yrklab) / [GitHub Sponsors](https://github.com/sponsors/YR-KEN426).
Support is a thank-you, not a purchase: it does not unlock features or buy priority. It helps pay for development time and running costs such as the domain name, and other platforms are a shared goal with no promised dates.

## Thank you to supporters / ขอบคุณผู้สนับสนุน

Thank you! If you'd like your name or a nickname on our thank-you list, email support@yrklab.com with the name to show. You can ask us to change or remove it at any time.

ขอบคุณครับ ถ้าต้องการให้ใส่ชื่อหรือชื่อเล่นในรายชื่อขอบคุณ ส่งอีเมลมาที่ support@yrklab.com พร้อมชื่อที่ต้องการให้แสดง ขอแก้หรือลบได้ทุกเมื่อ

## How it is made

YRK PDF is built with .NET and open-source components under permissive licenses (PDFium, PDFsharp,
Tesseract, ACadSharp, Velopack and others); their license texts ship with the program (? Help ▸ About).
The code is developed with the help of AI coding tools; the maintainer reviews and tests every change and
signs every release. "No AI" means the program never sends your documents to an AI service.
