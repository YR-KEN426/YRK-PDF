# เครื่องมือ fuzz (ขั้น 4 ของ plan 1.2.6)

ป้อนไฟล์เสียรูปเข้าตัวอ่านของโปรแกรมเอง แล้วดูว่าได้ error ที่คาดไว้หรือไม่ (ไม่แครช ไม่ค้าง ไม่กินหน่วยความจำไม่จำกัด)
อยู่นอก solution และไม่ถูกฝังในตัวติดตั้ง ใช้ .NET 10 SDK บน Windows รันจากราก repo

## เวอร์ชันที่ล็อก (ใช้เฉพาะแหล่งทางการ)
| เครื่องมือ | เวอร์ชัน | สัญญาอนุญาต | ที่มา |
|---|---|---|---|
| SharpFuzz (แพ็กเกจในโปรเจกต์) | 2.3.0 | MIT | NuGet |
| SharpFuzz.CommandLine (`dotnet-tools.json`) | 2.3.0 | MIT | NuGet |
| libfuzzer-dotnet-windows.exe | v2025.05.02.0904, sha256 `17af5b3f6ff4d2c57b44b9a35c13051b570eb66f0557d00015df3832709050bf` | MIT | GitHub release ของ Metalnem/libfuzzer-dotnet |

ทั้งหมดเป็นเครื่องมือทดสอบ ไม่ติดกฎห้าม GPL ไฟล์ `libfuzzer-dotnet-windows.exe` อยู่ใน `tools/Fuzz/.tools/` (git ignore ไม่ commit)
ดาวน์โหลดเองจาก `https://github.com/Metalnem/libfuzzer-dotnet/releases/tag/v2025.05.02.0904` แล้วตรวจ sha256 (สคริปต์ตรวจให้ก่อนรันโหมด libfuzzer)

## รัน
```powershell
.\tools\Fuzz\run-fuzz.ps1 -Seconds 900 -Mode mutate -Seed 1            # ทุกเป้าหมาย
.\tools\Fuzz\run-fuzz.ps1 -Seconds 600 -Mode libfuzzer -Targets cos,sig
```
- build ด้วย `-p:RunAnalyzers=false` (analyzers ของ repo ช้าและไม่ใช่ส่วนของการ fuzz; ตรวจ analyzers ที่ build ปกติของ solution)
- ผล corpus ที่โต และ input ผิดปกติอยู่ใน `tools/Fuzz/work/<target>/` (ignore) สรุปที่ `work/summary.txt`
- โหมด `mutate` เป็นทางสำรองที่ทำซ้ำได้ (random seed เดียวกัน = ลำดับ mutation เดียวกัน) ไม่ instrument assembly
- โหมด `libfuzzer` instrument `Yrk.PdfStudio.Core.dll` และ `YrkEasyPdf.dll` ในสำเนาใต้ `work/bin` เท่านั้น
- ทำซ้ำ/ย่อ input ที่ผิดปกติ (ต้อง build แล้ว): `dotnet tools\Fuzz\work\bin\Yrk.Fuzz.dll run <target> <ไฟล์>` และ `... minimize <target> <ไฟล์> work\min\<ชื่อ>.bin`
- สร้าง seed ใหม่: `dotnet tools\Fuzz\work\bin\Yrk.Fuzz.dll gen-seeds` (เขียนที่ `tools/Fuzz/seeds/<target>/` ขนาดรวมเล็ก commit ได้)

## เป้าหมาย
`cos` (CosDocument.Load), `sig` (PdfSignatureVerifier.Verify แบบออฟไลน์ ไม่ตรวจ CRL), `backup-inspect`, `backup-import`,
`backup-zip` (ห่อ input เป็น ZIP แล้วเข้ารหัสด้วยรหัสทดสอบผ่านรูปแบบจริง เพื่อให้ fuzz เข้าถึงโค้ด manifest/path หลังถอดรหัส),
`settings`, `stamps`, `etax`, `recent`, `bookmarks`, `positions`, `recovery`, `signature-art`, `page-clipboard`, `svg`

ทุกเป้าหมายเขียนไฟล์ใน temp ของ harness (`work/`) เท่านั้น ไม่แตะ `%LOCALAPPDATA%\YRK`
ข้าม: `digital-sign` (`DigitalSignSettings` ใช้พาธตายตัวที่ตั้งไม่ได้ จึงแยกจากข้อมูลผู้ใช้ไม่ได้), PDFium (native, พึ่ง `PdfResourceLimitTests`)

exception ที่ "คาดไว้" ต่อเป้าหมายอยู่ใน `Targets.Expected` พร้อมคอมเมนต์; นอกนั้น (NullReference, IndexOutOfRange, Overflow, OOM, ค้าง ฯลฯ) นับเป็นผิดปกติ
