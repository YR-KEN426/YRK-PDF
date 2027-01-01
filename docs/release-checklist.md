# เช็กลิสต์ก่อนปล่อยรุ่น (สำหรับ Ken)

- โฟลเดอร์ปล่อยรุ่น (`artifacts\releases\win-x64` และโฟลเดอร์ที่จะอัปโหลด) ต้องไม่มีไฟล์ `*-vmtest.*` ตรวจก่อนรัน Snapshot และก่อน Upload
- ก่อนปล่อยทุกรุ่น รัน `powershell -ExecutionPolicy Bypass -File build\check-licenses.ps1` และตรวจว่าผ่าน
- วันที่ปรับปรุงนโยบายความเป็นส่วนตัวของรุ่น 2.0.0 กรอกแล้ว (13 ธ.ค. 2569 / 13 December 2026) ใน `docs/release-repo/site-src/privacy/index.html`, `docs/release-repo/site-src/en/privacy/index.html`, `src/Yrk.PdfStudio.App/Assets/Privacy/privacy.th.txt` และ `privacy.en.txt` หากนโยบายเปลี่ยนอีกก่อนปล่อย ให้แก้วันที่ทั้ง 4 ไฟล์ แล้วรัน `powershell -File build\export-privacy.ps1` และ `powershell -File build\export-privacy.ps1 -Check` ก่อน build

## ทดสอบการอัปเดตก่อนปล่อย

1. **ตั้งเลขรุ่น** ใน PowerShell หน้าต่างเดียวที่ใช้ตลอด (ทุกคำสั่งในรายการใช้ตัวแปรนี้ ห้ามพิมพ์เลขรุ่นเอง):
   ```powershell
   $Ver = "x.y.z"      # รุ่นที่จะปล่อย
   $PrevVer = "x.y.z"  # รุ่นก่อนหน้าที่ติดตั้งอยู่
   ```
2. Ken build และเซ็น **feed ทดสอบรุ่น $Ver** ด้วยกุญแจอัปเดต แล้วรัน `Snapshot` ทันทีหลัง build สำเร็จ ก่อนคัดลอกไฟล์ไปทดสอบ feed
   ```powershell
   cd "D:\Software Project\YRK-PDF"
   powershell -ExecutionPolicy Bypass -File build\release.ps1 -GitHubRepo YR-KEN426/yrk-easy-pdf-release -ReleaseNotes docs\release-notes\$Ver.md
   if ($LASTEXITCODE -ne 0) { throw 'Release build failed.' }
   powershell -ExecutionPolicy Bypass -File build\release-draft.ps1 -Version $Ver -Action Snapshot
   if ($LASTEXITCODE -ne 0) { throw 'Release snapshot failed.' }
   ```
   - `Snapshot` บันทึก SHA-256 ไว้ใน `release-manifest-$Ver.json` และเก็บ manifest เดิมไว้หากไฟล์เปลี่ยน เมื่อ Snapshot ผ่านแล้ว สร้างโฟลเดอร์ทดสอบแยก เช่น `C:\yrk-test\feed` คัดลอกจาก `artifacts\releases\win-x64` มาแค่ `YRK.EasyPdf-$Ver-full.nupkg`, `YRK.EasyPdf-$Ver.sig`, `YRK.EasyPdf-$Ver.content.sig` และไฟล์ feed (`releases.win.json`, `assets.win.json`, `RELEASES` ถ้ามี) เพราะสคริปต์ในข้อถัดไปต้องการ `-full.nupkg` ไฟล์เดียว
   - แพ็กเกจนี้เซ็นด้วยกุญแจจริง ห้ามส่งให้ใครหรืออัปโหลด
3. ที่โฟลเดอร์โปรเจกต์ รัน (สคริปต์นี้ไม่ต้องใช้กุญแจ):
   ```powershell
   cd "D:\Software Project\YRK-PDF"
   powershell -File build\make-tampered-feed.ps1 -Feed "C:\yrk-test\feed" -FixFeedHash
   ```
   - จะได้โฟลเดอร์ใหม่ 2 อัน ข้างโฟลเดอร์ feed: `-tampered-updateexe` (แก้ `Update.exe` ในแพ็กเกจ) และ `-tampered-sig` (แก้ลายเซ็น 1 byte)
   - ควรใส่ `-FixFeedHash` เพื่อให้ hash ใน feed ตรงกับแพ็กเกจที่แก้ ไม่อย่างนั้น Velopack อาจปฏิเสธเองก่อนถึงการตรวจลายเซ็นของเรา แล้วเราจะไม่รู้ว่าการตรวจของเราทำงานจริงหรือไม่
   - สคริปต์ไม่แก้โฟลเดอร์ต้นทาง และตรวจ hash ของทุกไฟล์ก่อนและหลังให้เอง ถ้ามีโฟลเดอร์ผลลัพธ์อยู่แล้วต้องใส่ `-Force`
4. ติดตั้ง **$PrevVer** ให้เรียบร้อย หาตำแหน่ง `Update.exe` ที่ติดตั้งจริง (เครื่อง Ken อยู่ที่ `%LocalAppData%\YRK.EasyPdf\Update.exe`) แล้วจด hash ไว้:
   ```powershell
   Get-FileHash "$env:LOCALAPPDATA\YRK.EasyPdf\Update.exe" -Algorithm SHA256
   ```
5. ทดสอบทีละโฟลเดอร์ ให้เริ่มจาก $PrevVer ที่ติดตั้งใหม่ทุกครั้ง และปิดโปรแกรมระหว่างแต่ละรอบ ลำดับคือ `-tampered-updateexe` แล้ว `-tampered-sig` แล้วจึงทดสอบ feed ที่ถูกต้องเป็นรอบสุดท้าย
   - ใน PowerShell หน้าต่างเดียวกัน ให้ตั้ง `$env:YRK_PDFSTUDIO_UPDATE_URL = '<path เต็มของโฟลเดอร์>'` แล้วเปิดโปรแกรมที่ติดตั้งไว้จากหน้าต่างนั้น (`Start-Process "$env:LOCALAPPDATA\YRK.EasyPdf\current\YrkEasyPdf.exe"`) ห้ามเปิดจาก Start Menu หรือที่ตัวติดตั้งเปิดให้เอง เพราะจะไม่ได้ค่า feed ทดสอบ (ดูที่หน้าเกี่ยวกับ ต้องขึ้น "Updates from" เป็นโฟลเดอร์ทดสอบ)
   - ไปที่ **เกี่ยวกับ YRK PDF → ตรวจหาการอัปเดตตอนนี้**
6. ผลที่ต้องได้:
   - **แพ็กเกจที่ถูกแก้ทั้ง 2 แบบ:** ขึ้นข้อผิดพลาด ไม่มีปุ่มรีสตาร์ท และรุ่นยังเป็น $PrevVer จากนั้นรัน `Get-FileHash` กับ `Update.exe` อีกครั้ง ค่าต้องเท่ากับที่จดไว้ และในโฟลเดอร์ packages ต้องไม่มีแพ็กเกจที่ถูกปฏิเสธค้างอยู่ (ดูทั้งโฟลเดอร์ `packages` ใต้โฟลเดอร์ติดตั้ง)
   - **feed ที่ถูกต้อง:** มีอัปเดตให้ ขึ้นปุ่มรีสตาร์ท กดแล้วได้ $Ver
   - ทำรอบ feed ที่ถูกต้อง 2 ครั้ง (เริ่มจาก $PrevVer ใหม่ทุกครั้ง): ครั้งแรกกดรีสตาร์ทจาก**หน้า Home** ครั้งที่สองเปิด PDF แล้วกดจาก**แท็บเอกสาร**
   - ระหว่างดาวน์โหลด (ของใหม่ใน 1.1.8 เห็นครั้งแรกในรอบนี้): แถบขึ้น % และ MB ทั้งบน Home และในแท็บ; ถ้าสะดวกตัดเน็ตกลางทาง ครบ 30 วินาทีต้องมีข้อความเตือน และกดยกเลิกแล้วแถบไม่ค้าง
7. **ตรวจในตัวที่ติดตั้งจริง** ($Ver ที่ได้จากข้อ 6 ซึ่งเป็น Release build เดียวกับที่จะปล่อย):
   - เปิด**ทุกหน้าต่างที่ใหม่หรือถูกแก้ในรุ่นนี้** ทั้งภาษาไทยและอังกฤษ ดูว่าเปิดได้และข้อความครบ (1.1.5 หน้าต่างนโยบายเปิดไม่ได้ ทั้งที่เทสต์ผ่านครบ)
     - รุ่น 1.2.5: ตั้งค่า → ธีม (ตามระบบ/สว่าง/มืด) + สลับธีม Windows ขณะเปิด, แถบสถานะล่าง (เลขหน้า Ctrl+G, ซูม), ช่องค้นหา (^ v ข้างตัวเลข, Enter/Shift+Enter), กล่อง "บันทึกการเปลี่ยนแปลง?" ทุกปุ่ม + Esc/X, ล้างรายการ (ช่องติ๊ก, Esc = ไม่ล้าง) จากหน้าแรก/เมนู/ความเป็นส่วนตัว, นำเข้าลายเซ็นจากรูปถ่าย, หน้าต่างสแกน/พิมพ์ที่ 150%, ช่วยเหลือ → คู่มือ ต้องเป็นคู่มือ $Ver
     - รุ่น 1.2.4: หน้า Home (ค้นหา Ctrl+F, แท็บหมวด, ใช้บ่อย/ทั้งหมด, tooltip การ์ด, ลากไฟล์มาวาง, ไฟล์ล่าสุด + ล้างรายการ), หน้าต่างความเป็นส่วนตัว, ฟอร์ม e-Tax (การ์ด 4 ใบ, แถบยอดสุทธิ, เคล็ดลับรหัสไปรษณีย์), หน้าต่างตรายาง (Ribbon/Seal, ช่องวันที่เดียว) + วางตราแล้วบันทึก, สำรอง/นำเข้าข้อมูล, ช่วยเหลือ → คู่มือ ต้องเป็นคู่มือ $Ver
     - รุ่น 1.2.3: แปลงเอกสารสแกน + หน้าตรวจทานคำ, หน้าต่างลายน้ำ (หลายบรรทัด), กล่อง error ใหม่ + ช่วยเหลือ → คัดลอกข้อมูลแจ้งปัญหา, หน้าต่างเซ็น Digital ID, หน้าต่างเพิ่มที่คั่น + แท็บที่คั่น, เมนูคลิกขวาภาพย่อ/หน้า, e-Tax (รหัสไปรษณีย์ + หมายเหตุโหมดอังกฤษ), เปิดหลายไฟล์, ช่วยเหลือ → คู่มือ ต้องเป็นคู่มือ $Ver (มีหัวข้อที่คั่นและคัดลอก/วางหน้า)
     - เปิดไฟล์ไปหน้า 30 ปิด เปิดใหม่ต้องกลับมาหน้า 30
   - **เซ็น LTV จริง 1 ครั้ง** Claude ทำแทน Ken (Ken ตกลง 2026-11-09): ใช้ใบรับรองทดสอบชั่วคราว + ตราประทับเวลาจริงของ DigiCert ตอนเปิดเน็ต แล้วตรวจลายเซ็นว่าผ่าน (1.1.6 พบว่า CA เปลี่ยนรูปแบบ CRL ได้โดยไม่บอก) วิธีนี้ไม่ได้ทดสอบ CRL ของ CA ที่ออก Digital ID จริง
   - หากแก้โค้ดหลังทดสอบ feed ให้กลับไปข้อ 2 เก็บ manifest ชุดเดิมเป็นหลักฐานไว้นอกโฟลเดอร์ release แล้ว build และรัน `Snapshot` สำหรับชุดใหม่ก่อนทดสอบ feed ซ้ำครบทุกข้อ
8. เสร็จแล้ว:
   - รัน `Remove-Item Env:YRK_PDFSTUDIO_UPDATE_URL`
   - ถ้าเคยตั้งค่านี้แบบถาวรด้วย `setx` ให้ลบด้วย `[Environment]::SetEnvironmentVariable('YRK_PDFSTUDIO_UPDATE_URL', $null, 'User')`
   - ลบ `C:\yrk-test\feed` และโฟลเดอร์ tampered ทั้ง 2 อัน
9. **ปล่อยจริง (เมื่อทุกข้อผ่าน):**
   - ตั้ง `GITHUB_TOKEN` ใน PowerShell หน้าต่างนี้ด้วย token ที่มีสิทธิ์ **Contents: read and write** ใน `yrk-easy-pdf-release` ใช้คำสั่งนี้เพื่อซ่อน token ตอนพิมพ์ หรือใช้ `$env:GITHUB_TOKEN = gh auth token` ถ้าล็อกอิน `gh` ไว้แล้ว
     ```powershell
     $env:GITHUB_TOKEN = [Net.NetworkCredential]::new('', (Read-Host 'GitHub token' -AsSecureString)).Password
     ```
   - ใช้ไฟล์และ manifest ชุดเดิมจากข้อ 2–8 ใน `artifacts\releases\win-x64` หากต้อง build, pack, เซ็น หรือ build คู่มือซ้ำ หรือไฟล์ใดเปลี่ยนหลังทดสอบ ให้กลับไปข้อ 2 เพื่อ Snapshot และทดสอบใหม่
   - รัน `Upload -DryRun` เพื่อเทียบ SHA-256 กับ manifest และตรวจ JSON ของรายการ asset จากนั้นรัน `Upload` เพื่อสร้าง draft สคริปต์จะดาวน์โหลดไฟล์กลับมาตรวจทุก hash และลายเซ็นทั้งสอง แล้วหยุดที่ draft
     ```powershell
     cd "D:\Software Project\YRK-PDF"
     $ReleaseRepo = 'YR-KEN426/yrk-easy-pdf-release'
     powershell -ExecutionPolicy Bypass -File build\release-draft.ps1 -GitHubRepo $ReleaseRepo -Version $Ver -Action Upload -DryRun
     if ($LASTEXITCODE -ne 0) { throw 'Release dry run failed.' }
     powershell -ExecutionPolicy Bypass -File build\release-draft.ps1 -GitHubRepo $ReleaseRepo -Version $Ver -Action Upload
     if ($LASTEXITCODE -ne 0) { throw 'Draft upload failed.' }
     powershell -ExecutionPolicy Bypass -File build\release-draft.ps1 -GitHubRepo $ReleaseRepo -Version $Ver -Action VerifyDraft
     ```
   - เมื่อ `VerifyDraft` ผ่าน ให้ Ken รัน `Open` เอง สคริปต์จะดาวน์โหลดและตรวจใหม่ทั้งหมดก่อนถาม ให้พิมพ์ `PUBLISH` เว้นวรรคตามด้วยเลขรุ่นจริง เช่น `PUBLISH 1.2.6` หลังเปิด สคริปต์จะอ่าน release กลับมาเทียบ ID ชื่อ และ digest ของ asset กับชุดที่ตรวจไว้ หากต่างกันจะสั่งคืนเป็น draft แล้วรายงานข้อผิดพลาด
     ```powershell
     powershell -ExecutionPolicy Bypass -File build\release-draft.ps1 -GitHubRepo $ReleaseRepo -Version $Ver -Action Open
     ```
   - ดาวน์โหลด `YRK.EasyPdf-$Ver-full.nupkg`, `YRK.EasyPdf-$Ver.sig` และ `YRK.EasyPdf-$Ver.content.sig` จาก GitHub release ที่เปิดสาธารณะลงในโฟลเดอร์ใหม่ แล้วตั้ง `$OnlineDir` เป็นพาธโฟลเดอร์นั้นและตรวจลายเซ็นทั้งสอง
     ```powershell
     dotnet run --project build\UpdateSigner -c Release --no-build --no-restore -- verify --package "$OnlineDir\YRK.EasyPdf-$Ver-full.nupkg" --id YRK.EasyPdf --version $Ver --sig "$OnlineDir\YRK.EasyPdf-$Ver.sig" --content-sig "$OnlineDir\YRK.EasyPdf-$Ver.content.sig"
     ```
   - ทำขั้นตอนหลังปล่อยในหัวข้อ "การออกรุ่น" ของ `PROJECT_NOTES.md` ตั้งแต่ข้อ 3 เป็นต้นไป สคริปต์ `build-site.ps1` ใช้ไฟล์คู่มือที่มีอยู่แล้ว

## แผนแก้ด่วนหลังลง Microsoft Store (ใช้ตั้งแต่ 2.0.0)

Store ตรวจแพ็กเกจใหม่ได้ถึง 3 วันทำการต่อรอบ ส่วนรุ่น GitHub ปล่อยได้ทันที จึงแก้ทั้งสองช่องทางด้วยโค้ดชุดเดียวกันแต่ออกไม่พร้อมกัน

1. **แยกความร้ายแรง:** ร้ายแรง = ข้อมูลผู้ใช้หาย, ไฟล์ที่บันทึกเสีย, ลายเซ็นผิด/ตรวจผิด, ปิดทับรั่ว, แครชตอนเปิดโปรแกรม, อัปเดตผิดช่องทาง → ทำตามข้อ 2–6 ทันที; ไม่ร้ายแรง → รวมไว้รุ่นแก้บั๊กถัดไปตามปกติ
2. **แก้บน branch เดียว** จาก tag ของรุ่นที่มีปัญหา เปลี่ยนเฉพาะจุด + เทสต์ที่จับบั๊กนั้น; Codex read-only ตรวจ diff; เลขรุ่นขึ้นหลักสุดท้าย (เช่น 2.0.0 → 2.0.1)
3. **รุ่น GitHub ก่อน:** ทำตามหัวข้อ "ทดสอบการอัปเดตก่อนปล่อย" ข้างบนครบทุกข้อ (ห้ามข้ามรอบ feed ทดสอบแม้รีบ) แล้วปล่อยด้วย `release-draft.ps1`
4. **รุ่น Store ตาม:** สร้างแพ็กเกจจาก commit เดียวกันด้วย `build/make-store-msix.ps1`, รัน WACK, ส่งใน Partner Center โดยเขียนใน Notes for certification ว่าเป็นการแก้ด่วนและแก้อะไร; ถ้าต้องการเร็วกว่าปกติ ขอผ่านช่อง support ของ Partner Center ได้ แต่ไม่รับประกัน
5. **ระหว่างรอ Store:** ประกาศบนหน้าเว็บ (และใน GitHub release) ว่าปัญหาคืออะไร วิธีหลบ และผู้ใช้ที่รีบดาวน์โหลดรุ่น GitHub ได้ (ข้อมูลอยู่ที่เดียวกัน ใช้ร่วมกันได้); ถ้าบั๊กทำให้ข้อมูลเสีย ให้พิจารณาซ่อนแอปจาก Store ชั่วคราว (Partner Center → Availability) แทนการรอ
6. **หลัง Store ผ่าน:** ติดตั้งจาก Store จริงบนเครื่องทดสอบ ยืนยันว่าเลขรุ่นใหม่และบั๊กหาย แล้วเอาประกาศบนหน้าเว็บออก; จดบทเรียนใน `PROJECT_NOTES.md`
