param([string]$Out)
$word = New-Object -ComObject Word.Application
$word.Visible = $false
try {
  $doc = $word.Documents.Add()
  $r = $doc.Content
  $r.Font.Name = 'TH Sarabun New'
  $r.Font.Size = 16
  $r.Text = "สัญญาจ้างทำของ (ข้อมูลสมมติสำหรับทดสอบ)`r" +
    "ระหว่าง บริษัท ตัวอย่าง จำกัด (ผู้ว่าจ้าง) กับ นายสมชาย ทดสอบ (ผู้รับจ้าง)`r" +
    "เลขประจำตัวประชาชน 1-1037-04582-21-0`r" +
    "ที่อยู่ 99/9 ถนนสมมติ แขวงทดลอง เขตตัวอย่าง กรุงเทพมหานคร 10000`r" +
    "ข้อ 1 ผู้รับจ้างตกลงติดตั้งระบบไฟฟ้าสำนักงาน"
  $doc.ExportAsFixedFormat($Out, 17)
  $doc.Close([ref]0)
} finally { $word.Quit() }
