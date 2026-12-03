# ข้อความกฎหมายและคำเตือน (1.2.7 ขั้น 9b) — Ken อนุมัติทั้งหมด (A–G) 2026-12-03

ร่างโดย Claude 2026-12-03 ข้อความนี้ไม่ใช่คำปรึกษาทางกฎหมาย ข้อ B (ลายเซ็น) และข้อความ e-Tax เดิม ถ้าสะดวกให้ผู้รู้กฎหมายไทยดูก่อนส่ง Store
Ken ทำเครื่องหมายแต่ละข้อ: ✅ ใช้ได้ / ✏️ แก้ (เขียนสิ่งที่ต้องการ) / ❌ ไม่ใส่
ข้อความที่อนุมัติแล้วใช้ชุดเดียวกันทุกจุด (โปรแกรม คู่มือ เว็บ README Store) ตามตาราง C ใน `license-audit.md`

## A. หน้า About (ใต้บรรทัด ©)

**A1 ไม่รับประกัน**
- TH: YRK PDF ให้ใช้ฟรีตามสภาพที่เป็นอยู่ (as is) โดยไม่มีการรับประกันใด ๆ ตามสัญญาอนุญาต Apache-2.0 โปรดตรวจผลลัพธ์ทุกครั้งก่อนนำไปใช้หรือส่งต่อ
- EN: YRK PDF is free and provided "as is", without warranty of any kind, under the Apache License 2.0. Check the result before you rely on it or share it.

**A2 เครื่องหมายการค้า**
- TH: ชื่อ YRK, YRK LAB, YRK PDF และไอคอน ไม่อยู่ในสัญญาอนุญาต รุ่นที่ดัดแปลงต้องใช้ชื่อและไอคอนของตัวเอง ดาวน์โหลดรุ่นทางการจาก pdf.yrklab.com หรือ Microsoft Store เท่านั้น
- EN: The names YRK, YRK LAB, YRK PDF and the icon are not covered by the license; modified versions must use their own name and icon. Get official releases only from pdf.yrklab.com or the Microsoft Store.

**A3 สิทธิ์ในเอกสารของผู้ใช้**
- TH: คุณต้องมีสิทธิ์ในเอกสาร รูปลายเซ็น และตรายางที่ใช้กับโปรแกรมนี้
- EN: You are responsible for having the rights to the documents, signatures and stamps you use with this program.

**A4 ลิงก์** "ข้อกฎหมายและข้อจำกัด" / "Legal notes and limitations" → บทในคู่มือ (และหัวข้อบนเว็บ)

## B. ลายเซ็น

**B1 หน้าสร้าง Digital ID** (แทนบรรทัดเดิมเรื่อง CA)
- TH: Digital ID ที่สร้างเองใช้ยืนยันว่าเอกสารไม่ถูกแก้หลังเซ็น เหมาะกับการใช้ภายในหรือกับผู้รับที่ตกลงกันไว้แล้ว ผลทางกฎหมายตาม พ.ร.บ.ว่าด้วยธุรกรรมทางอิเล็กทรอนิกส์ ขึ้นกับวิธีเซ็นและใบรับรองที่ใช้ ถ้าต้องการความน่าเชื่อถือสูง ให้ใช้ใบรับรองจากผู้ให้บริการออกใบรับรอง (CA) และถามผู้รับก่อนว่ายอมรับลายเซ็นแบบใด
- EN: A Digital ID you create yourself proves that the document has not changed since it was signed. It suits internal use or recipients who have agreed to it. Its legal effect depends on the signing method and certificate used; for higher assurance, use a certificate from a certificate authority (CA) and ask the recipient which signatures they accept.

**B2 ลายเซ็นแบบรูปภาพ (Fill & Sign › Sign)** — ในหน้าต่างวาด/นำเข้าลายเซ็น
- TH: ลายเซ็นแบบรูปภาพเป็นภาพบนหน้าเอกสาร ไม่ได้ป้องกันการแก้ไข ถ้าต้องการลายเซ็นที่ตรวจสอบได้ ให้ใช้ Digital ID ใช้รูปลายเซ็นและตรายางของคุณเอง หรือที่ได้รับอนุญาตเท่านั้น
- EN: An image signature is a picture on the page and does not protect the document from changes; use a Digital ID for a verifiable signature. Use only your own signature and stamp images, or ones you are authorised to use.

## C. ปิดทับข้อมูลลับ — ในหน้ายืนยันก่อนปิดทับ (Ken อนุมัติข้อความแก้ไข 2026-12-03)
- TH: ข้อความและภาพที่อยู่ใต้กรอบจะถูกลบออกจากไฟล์ ส่วน bookmark, คุณสมบัติเอกสาร (Properties) และข้อความแทนภาพจะถูกลบออกทั้งไฟล์ บางหน้าอาจถูกแปลงเป็นภาพ ตรวจไฟล์ผลลัพธ์ก่อนส่งต่อทุกครั้ง
- EN: Text and images under the boxes are removed from the file. Bookmarks, document properties and alternate text are removed from the whole document. Some pages may be turned into images. Check the result before you share it.
- **ทำไมร่างแรกผิด:** ร่างแรกเขียนว่า bookmark, Properties และข้อความแทนภาพ "ไม่ได้ถูกค้น" (อาจยังเหลือคำที่ปิดทับ) ตามบรรทัดข้อจำกัดเดิมใน README แต่โค้ดจริง (`PdfRedactor.StripHiddenData`) ลบ Info, Metadata, StructTreeRoot (ข้อความแทนภาพ), MarkInfo และ Outlines (bookmark) ออกทั้งเอกสารทุกครั้ง ข้อความในหน้ายืนยันเดิมก็บอกว่าลบอยู่แล้ว บรรทัดใน README ล้าสมัย จึงแก้ทั้งร่างและ README ให้ตรงโค้ด

## D. e-Tax — คงข้อความเดิม (ไม่ได้รับรองจากกรมสรรพากร / ไม่ใช่ผู้ให้บริการ / ผู้ใช้ส่งเอง) ตรวจแค่ว่า th/en ตรงกันทุกจุด

## E. นโยบายความเป็นส่วนตัว (B-003)
- ข้อ 2 เพิ่ม: "และข้อมูลทิศทางตัวหนังสือสำหรับการหมุนหน้าอัตโนมัติ (ประมาณ 10 MB) จากแหล่งเดียวกัน หลังจากที่คุณกดยืนยัน" / "and the text-orientation data for automatic page rotation (about 10 MB) from the same source, after you confirm"
- ตารางข้อมูลในเครื่อง: แถว "ข้อมูลภาษา OCR" → "ข้อมูลภาษา OCR และข้อมูลทิศทางตัวหนังสือ"
- "ปรับปรุงล่าสุด" เป็นวันที่ปล่อย 1.2.7 (th พ.ศ. / en ค.ศ.)
- ปลายทางเครือข่ายที่พบในโค้ด 2026-12-03: GitHub (อัปเดต, tessdata_fast), timestamp.digicert.com (ค่าเริ่มต้น), CRL/OCSP ของ CA ในใบรับรอง; ลิงก์ที่เปิดในเบราว์เซอร์ตอนผู้ใช้กด: Google Forms, GitHub, Ko-fi, pdf.yrklab.com — ตรงกับนโยบาย ยกเว้นข้อมูลทิศทาง (ยืนยันซ้ำด้วย I-09/S-11)

## F. README: ประโยคสนับสนุน (เสนอแก้ ไม่เกี่ยวกับโปรแกรม)
เดิมบอกว่าเงินสนับสนุน "pays for ... the costs of other platforms (Windows on ARM, Android, macOS, iOS)" ซึ่งอ่านแล้วเหมือนสัญญาว่าจะได้แพลตฟอร์มใหม่ ขัดกับหลัก "เป้าหมายร่วม ไม่ใช่ของตอบแทน" (Store 10.8.2)
- EN เสนอ: Support is a thank-you, not a purchase: it does not unlock features or buy priority. It helps pay for a code-signing certificate and development time, and other platforms are a shared goal with no promised dates.
- TH เสนอ: การสนับสนุนเป็นการขอบคุณ ไม่ใช่การซื้อ ไม่ได้ปลดล็อกฟีเจอร์หรือได้สิทธิ์พิเศษ เงินช่วยค่าใบรับรองเซ็นโค้ดและเวลาพัฒนา ส่วนแพลตฟอร์มอื่นเป็นเป้าหมายร่วมที่ยังไม่มีกำหนดเวลา

## F2. หน้าภายนอก (เพิ่ม 2026-12-03 — Ken อนุมัติแล้ว; หน้า Sponsors/Ko-fi Ken แก้เองในบัญชี)
ใช้ประโยคสนับสนุนชุดเดียวกับ F ทุกจุด: `README.md` (repo หลัก), `docs/release-repo/README.md` (ขึ้น repo ปล่อยรุ่นพร้อม 1.2.7), GitHub Sponsors, Ko-fi
- **GitHub Sponsors (อ่านหน้า public 2026-12-03):**
  - ส่วน "ใช้เงินทำอะไร": ตัด "Apple Developer fee, Google Play fee and test devices" ออก หรือเปลี่ยนเป็นประโยค F
  - ส่วน "Next on the plan" ล้าสมัย (dark mode, สแกนทำแล้ว; เซ็นโค้ดจะได้จาก Store) → เปลี่ยนเป็น "ถัดไป: ลง Microsoft Store (2.0.0) แล้วดูแลแก้บั๊กและคำขอผู้ใช้; แพลตฟอร์มอื่นเป็นเป้าหมายร่วม ไม่มีกำหนดเวลา"
  - Tier $5/$10 ที่ให้ "ชื่อใน README/หน้าดาวน์โหลด": เสนอเปลี่ยนเป็น "ขอบคุณ (ใส่ชื่อในหน้าขอบคุณได้ถ้าต้องการ)" เหมือนกันทุก tier ไม่ผูกชื่อบนหน้าดาวน์โหลดกับจำนวนเงิน — เพราะหน้าดาวน์โหลดคือหน้าที่แอป Store ลิงก์ไป (10.8.2 เรื่องของตอบแทนผู้บริจาค)
  - คงประโยค "ทุกความสามารถฟรี ไม่มีฟีเจอร์เฉพาะผู้สนับสนุน" ไว้
- **รายชื่อผู้สนับสนุน (Ken ตัดสิน 2026-12-03, PDPA): ต้องขอเองเท่านั้น (opt-in)** ไม่ผูกกับ tier ทุก tier เหมือนกัน
  - EN: Thank you! If you'd like your name or a nickname on our thank-you list, email support@yrklab.com with the name to show. You can ask us to change or remove it at any time.
  - TH: ขอบคุณครับ ถ้าต้องการให้ใส่ชื่อหรือชื่อเล่นในรายชื่อขอบคุณ ส่งอีเมลมาที่ support@yrklab.com พร้อมชื่อที่ต้องการให้แสดง ขอแก้หรือลบได้ทุกเมื่อ
  - รายชื่ออยู่ในส่วน "ขอบคุณผู้สนับสนุน" ของ README เท่านั้น ไม่อยู่บนหน้าดาวน์โหลด; ไม่ใส่ชื่อจาก GitHub/Ko-fi เองโดยไม่ได้ขอ
  - นโยบายความเป็นส่วนตัว ส่วน "เว็บไซต์นี้" เพิ่ม: "ถ้าคุณขอให้ใส่ชื่อในรายชื่อผู้สนับสนุน เราแสดงเฉพาะชื่อที่คุณให้มา และลบเมื่อคุณขอ" / "If you ask to be listed as a supporter, we show only the name you give us and remove it when you ask."
- **Ko-fi (Ken ส่งภาพ 2026-12-03):** About และโพสต์ต้อนรับใช้ได้ ("Tips ... don't unlock anything" ดีมาก) ไม่มีสัญญาแพลตฟอร์มหรือของตอบแทน; ตรวจเพิ่มว่าไม่ได้เปิด Goal/Shop/Membership/Commissions; ถ้าอยากเพิ่มประโยค opt-in รายชื่อด้านบนต่อท้าย About ก็ได้
- **Ko-fi (เดิม):** อ่านจากภายนอกไม่ได้ (403) Ken เปิดดูส่วน About/Goal/Shop เอง: ห้ามมี goal ผูกแพลตฟอร์ม/ฟีเจอร์ ("ครบ X บาทได้ Android"), ห้ามขายของหรือสิทธิ์ใน Shop/Membership ที่เกี่ยวกับโปรแกรม; ใช้ประโยค F
- **โปรไฟล์ GitHub / คำอธิบาย repo:** ไม่มีปัญหา

## G. บท "ข้อกฎหมาย ข้อจำกัด และคำเตือน" ในคู่มือ (ขั้น 16) — โครง
1. ไม่รับประกัน (A1) + license และ notices
2. เครื่องหมายการค้าและแหล่งดาวน์โหลดทางการ (A2)
3. สิทธิ์ในเอกสาร ลายเซ็น ตรายาง (A3, B2)
4. ลายเซ็นอิเล็กทรอนิกส์และ Digital ID (B1) + ข้อจำกัดจาก README (ยังไม่ฝังข้อมูล LTV ครบ, ยังไม่ทดสอบกับ Acrobat/EU DSS)
5. e-Tax (D)
6. ปิดทับ (C) + ข้อจำกัดจาก README
7. OCR อาจอ่านผิด ต้องตรวจ
8. ความเป็นส่วนตัว (ลิงก์นโยบาย)
