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
