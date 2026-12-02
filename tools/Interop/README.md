# ตรวจสอบความเข้ากันได้ของไฟล์

สคริปต์ `check-interop.ps1` เป็นเครื่องมือพัฒนาสำหรับตรวจไฟล์ PDF ผลลัพธ์ด้วย qpdf ตรวจ PDF e-Tax ตาม PDF/A-3U ด้วย veraPDF และตรวจ XML กับสคีมา e-Tax ที่จัดเตรียมไว้ภายนอก สคริปต์ไม่เป็นส่วนหนึ่งของโปรแกรม และเครื่องมือทั้งสองไม่ถูกฝังในแอป

## วิธีใช้

เปิด PowerShell 5.1 แล้วเรียก:

```powershell
.\tools\Interop\check-interop.ps1 -PdfDir .\artifacts\pdf -ETaxPdf .\sample\etax.pdf -XmlPath .\sample\invoice.xml -XsdDir 'D:\schemas\etax-v2'
```

`-PdfDir` ตรวจไฟล์ `*.pdf` ทุกไฟล์ในโฟลเดอร์และโฟลเดอร์ย่อยด้วย `qpdf --check` หากไฟล์เข้ารหัสให้เพิ่ม `-Password` สคริปต์จะไม่แสดงรหัสผ่านในตารางผล `-ETaxPdf` ส่ง PDF ตัวอย่างให้ veraPDF ตรวจ PDF/A-3U และเมื่อไม่ระบุ `-XmlPath` สคริปต์จะใช้ตัวช่วย .NET ที่ `tools/Interop/ExtractEmbedded` สกัด XML ที่ฝังอยู่ใน PDF ชั่วคราวแล้วตรวจสคีมาทุกไฟล์ ต้องมี .NET SDK และเครือข่ายหรือ cache NuGet สำหรับ build ครั้งแรก

ระบุ `-QpdfPath` และ `-VeraPdfPath` เพื่อเลือก executable เอง หากไม่ระบุ สคริปต์ค้นหา `qpdf` และ `verapdf` ใน PATH ตามลำดับ หากไม่มีโปรแกรม โฟลเดอร์ หรือสคีมา รายการนั้นแสดง `SKIPPED`; จะคืน exit code 1 เมื่อมี `FAIL` เท่านั้น

## เครื่องมือภายนอก

- qpdf: https://qpdf.sourceforge.io
- veraPDF: https://verapdf.org

ก่อนดาวน์โหลดหรือติดตั้ง ให้ Ken ยืนยันก่อน จากนั้นติดตั้งตามคำแนะนำของผู้จัดทำและเพิ่ม executable ใน PATH หรือส่งพาธด้วยพารามิเตอร์ข้างต้น เครื่องมือเหล่านี้เป็นของภายนอกและไม่ถูกนำไปรวมในโปรแกรม

## สคีมาและข้อจำกัด

ใช้สคีมา ขมธอ. 3-2560 v2.0 ที่ได้รับจากแหล่งทางการ/ชุดสคีมาที่โครงการใช้อยู่ โดยเก็บไว้นอก repository และส่งโฟลเดอร์ด้วย `-XsdDir` สคริปต์ค้นหา `TaxInvoice_CrossIndustryInvoice_2p0.xsd` หรือ `DebitCreditNote_CrossIndustryInvoice_2p0.xsd` ตามชนิดเอกสาร ไม่คัดลอกสคีมาเข้าที่เก็บโค้ด PDF ที่ไม่มี XML แนบจะเป็น `FAIL`; ไม่มี .NET SDK แสดง `SKIPPED` สำหรับการสกัด

veraPDF ตรวจข้อกำหนด PDF/A ไม่ตรวจความถูกต้องของ XML ที่แนบมา การตรวจ XML ใช้ `System.Xml.Schema` ของ .NET โดยห้าม DTD และปิด XML resolver ขณะอ่านอินพุต หากไม่มีไฟล์ XML ให้ตรวจ ผลจะแสดง `SKIPPED` พร้อมเหตุผล

