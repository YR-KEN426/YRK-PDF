# แผนใบรับรองเซ็นไฟล์สำหรับรุ่น GitHub

ตรวจข้อมูล 2026-12-23 จากเว็บของผู้ให้บริการและ GitHub (ราคาและเงื่อนไขเปลี่ยนได้ ตรวจอีกครั้งก่อนทำ) สถานะ: **พักไว้ตามที่ Ken ตัดสินใจ 2026-12-23 ยังไม่ได้ยื่น**

## ข้อเสนอ

ยังไม่ยื่น SignPath ตอนนี้ ให้หน้าเว็บชูปุ่ม Microsoft Store เป็นหลักต่อไป แล้วทบทวนเมื่อมีหลักฐานผู้ใช้มากขึ้น ถ้าต้องการให้มีชื่อผู้เผยแพร่ในลายเซ็นดิจิทัลเร็วกว่านั้น ให้พิจารณา Certum

เหตุผล: โครงการยังใหม่และหลักฐานผู้ใช้น้อย มีไฟล์ Microsoft ที่ไม่ใช่โอเพนซอร์สซึ่งต้องถามก่อน และต้องย้ายการ build ไป GitHub Actions ก่อนใช้งานจริง

## ใบรับรองช่วยอะไรได้

- Microsoft ระบุว่าไฟล์ใหม่ที่เซ็นแล้วยังอาจขึ้นคำเตือน SmartScreen จนกว่าจะสะสมความน่าเชื่อถือ อาจใช้หลายสัปดาห์และการติดตั้งหลายร้อยครั้ง ไม่มีเกณฑ์ตายตัว
- ข้อดีคือความน่าเชื่อถือสะสมข้ามรุ่นได้เมื่อใช้ใบรับรองเดิม ไฟล์ที่ไม่เซ็นต้องสะสมใหม่ตาม hash ของแต่ละรุ่น
- แอปที่ลงจาก Microsoft Store ไม่ขึ้นคำเตือนนี้
- ใบรับรองไม่แทนกุญแจเซ็นอัปเดตของ YRK ต้องใช้ทั้งสองอย่าง

## ทางเลือก

| ทางเลือก | ค่าใช้จ่าย | ชื่อผู้เผยแพร่ | งานที่ต้องทำ | ข้อจำกัด |
|---|---|---|---|---|
| Microsoft Store | มีอยู่แล้ว | ตามหน้า Store | ไม่มี | ไม่ครอบคลุมตัวติดตั้งจาก GitHub |
| SignPath Foundation | ฟรี | SignPath Foundation (ไม่ใช่ YRK หรือชื่อ Ken) | ย้าย build ไป GitHub Actions, ออกแบบขั้นเซ็นใหม่, เพิ่มหน้า Code signing policy | เขาพิจารณาชื่อเสียงโครงการและปฏิเสธได้ |
| Certum Open Source ในคลาวด์ | หน้าร้านแสดง €49 (ตรวจภาษีและอายุอีกครั้งก่อนซื้อ) | "Open Source Developer" ตามด้วยชื่อบุคคล | เพิ่มวิธีเซ็นผ่าน SimplySign ใน `build/sign.ps1` โดยคงลายเซ็นเดิมของ Microsoft ไว้ | Ken ต้องยืนยันตัวตน; ยังไม่ได้ทดสอบกับ Velopack |
| Azure Artifact Signing | เริ่ม $9.99/เดือน | ชื่อที่ยืนยัน | - | บุคคลธรรมดาต้องอยู่ในสหรัฐฯ หรือแคนาดา จึงใช้ไม่ได้ |

## ความพร้อมตามเงื่อนไข SignPath

| เงื่อนไข | สถานะ |
|---|---|
| สัญญาอนุญาต OSI ไม่มีรุ่นเสียเงินคู่กัน | ผ่าน (Apache-2.0) |
| ดูแลต่อเนื่องและปล่อยรุ่นแล้ว | ผ่าน |
| มีคำอธิบายหน้าดาวน์โหลด นโยบายความเป็นส่วนตัว และวิธีถอนการติดตั้ง | มีแล้ว ต้องตรวจถ้อยคำอีกครั้งก่อนยื่น |
| ไม่มีส่วนประกอบปิด | **ต้องถาม SignPath**: มี VC++ runtime 3 ไฟล์ และ `Microsoft.Windows.SDK.NET.dll`, `WinRT.Runtime.dll` ซึ่งไม่ใช่โอเพนซอร์ส เขายอมรับ "System Libraries" ตามนิยาม GPLv3 แต่ยังไม่ยืนยันว่ารวมไฟล์เหล่านี้ |
| ชื่อเสียงที่ตรวจสอบได้ | **เสี่ยงมาก**: repo สร้าง 2026-10-23, repo โค้ด 0 ดาว, repo ปล่อยรุ่น 1 ดาว, Setup และ Portable รวม 465 ดาวน์โหลดทุกรุ่น (รวมการทดสอบของเราเอง) |
| build ตรวจสอบย้อนกลับได้ | **ยังไม่ผ่าน**: build ในเครื่อง Ken ต้องย้ายไปเครื่องของ GitHub |
| หน้า Code signing policy | ยังไม่มี |
| MFA และบทบาท Author / Reviewer / Approver | Ken ต้องยืนยัน MFA ของ GitHub; ยังไม่ยืนยันว่าคนเดียวทำทุกบทบาทได้ |
| อนุมัติเซ็นด้วยมือทุกรุ่น | ทำได้ |

ฟอร์มยังระบุว่าหน้าดาวน์โหลดต้องบอกว่าใช้ SignPath Foundation เราจะไม่ใส่ข้อความนี้ก่อนได้รับอนุมัติ เพราะจะไม่เป็นความจริง ให้ถามเขาว่ารับร่างหน้าแทนได้ไหม

## จะกลับมาทบทวนเมื่อไร

ทบทวนเมื่อมีข้อใดข้อหนึ่ง (เป็นเกณฑ์ของเราเอง SignPath ไม่ได้ประกาศตัวเลข):

- มีบทความ รีวิว หรือกระทู้จากคนนอกที่อ้างอิงได้
- มีรีวิวใน Store และดาวน์โหลดจากผู้ใช้จริงต่อเนื่องหลายเดือน
- ผู้ใช้แจ้งปัญหา SmartScreen ของรุ่น GitHub บ่อย

## ถ้าตัดสินใจทำ SignPath

1. ถาม SignPath เรื่องไฟล์ Microsoft, ผู้พัฒนาคนเดียว และข้อความหน้าดาวน์โหลด
2. ทดลอง build บน GitHub Actions โดยไม่ปล่อยและไม่ใส่ความลับใด ต้องแยก `release.ps1` ก่อน เพราะตอนนี้ใช้กุญแจอัปเดตตั้งแต่ต้นสคริปต์
3. ออกแบบลำดับ: build บน GitHub → SignPath เซ็นไฟล์โปรแกรมของเรา → Velopack ประกอบแพ็กเกจ → SignPath เซ็น `Setup.exe` → Ken ตรวจ hash แล้วสร้าง `.sig` และ `.content.sig` ในเครื่อง ต้องหาวิธีเซ็น `Update.exe` ให้ทันก่อนประกอบ และถาม SignPath ว่าเซ็นไฟล์ของ Velopack ได้ไหม **กุญแจอัปเดตห้ามขึ้น GitHub** งานนี้เสี่ยงสูง ใช้ผู้ตรวจ 2 ตัว
4. ทดสอบอัปเดตจากรุ่นที่ไม่เซ็นไปรุ่นที่เซ็นใน VM
5. Ken ยื่นฟอร์มเอง

## ร่างคำตอบในฟอร์ม (ยังไม่ส่ง)

| ช่อง | คำตอบ |
|---|---|
| Project Name | YRK PDF |
| Repository URL | https://github.com/YR-KEN426/YRK-PDF |
| Download URL | https://pdf.yrklab.com/en/ |
| Privacy Policy URL | https://pdf.yrklab.com/en/privacy/ |
| Wikipedia URL | เว้นว่าง |
| Tagline | Free PDF reader and editor for Windows with open-source code, made for Thai documents. |
| Category | Productivity |
| Description | YRK PDF is a free desktop app for reading, editing, signing and organising PDF files on Windows. It is built with Thai documents in mind and includes text recognition for scanned Thai pages. Documents are processed on the user's computer. |
| Reputation | YRK PDF is a young project, first published on GitHub in October 2026. It is also published on Microsoft Store (product 9NSVPM7NG1QW). Release history and download counts are public: https://github.com/YR-KEN426/yrk-easy-pdf-release/releases (เพิ่มลิงก์จากคนนอกเมื่อมี ห้ามแต่งตัวเลข) |
| Maintainer Type | บุคคล (เลือกตามรายการจริงตอนยื่น) |
| Build System | GitHub Actions (กรอกได้เมื่อย้ายเสร็จแล้วเท่านั้น) |
| ชื่อ, อีเมล, การยอมรับเงื่อนไข, reCAPTCHA | Ken กรอกเอง |

## แหล่งอ้างอิง

- [เงื่อนไข SignPath Foundation](https://signpath.org/terms) (ยังระบุว่าเป็นฉบับร่าง) และ [ฟอร์มสมัคร](https://signpath.org/apply)
- [การเชื่อม SignPath กับ GitHub](https://about.signpath.io/documentation/trusted-build-systems/github)
- [SmartScreen reputation ของ Microsoft](https://learn.microsoft.com/en-us/windows/apps/package-and-deploy/smartscreen-reputation)
- [Certum Open Source Code Signing in the Cloud](https://shop.certum.eu/open-source-code-signing-on-simplysign.html)
- [Azure Artifact Signing](https://learn.microsoft.com/en-us/azure/artifact-signing/quickstart)
