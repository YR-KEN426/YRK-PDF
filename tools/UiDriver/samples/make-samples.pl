# Writes the made-up sample documents for the screenshots (guide, website, Store listing).
# Usage: perl make-samples.pl <output folder>   then run make-samples.ps1 to turn the pages into PDF.
use strict; use warnings; use utf8; use open qw(:std :encoding(UTF-8));
my $out = shift or die "output folder?";
sub put { my ($n, $t) = @_; open my $f, '>:encoding(UTF-8)', "$out/$n" or die "$n: $!"; print $f $t; close $f }
sub money { my $s = sprintf '%.2f', shift; 1 while $s =~ s/^(\d+)(\d{3})/$1,$2/; $s }
my $css = <<'C';
@page{size:A4;margin:16mm 17mm}*{box-sizing:border-box}body{font:10.5pt "Leelawadee UI",sans-serif;color:#222;margin:0}
h1{margin:0;font-size:19pt;color:#1f5aa8}h2{font-size:15pt;color:#1f5aa8;margin:0 0 6mm}.top{display:flex;justify-content:space-between;border-bottom:1.2mm solid #1f5aa8;padding-bottom:5mm}
.r{text-align:right}.s{font-size:9pt;color:#555;line-height:1.6}.boxes{display:flex;gap:6mm;margin:6mm 0}.box{flex:1;border:.3mm solid #cfd8e3;border-radius:2mm;padding:4mm;line-height:1.7}.box b{color:#1f5aa8}
table{width:100%;border-collapse:collapse}th{background:#1f5aa8;color:#fff;padding:2.8mm;text-align:left;-webkit-print-color-adjust:exact}td{padding:2.9mm;border-bottom:.2mm solid #d9e0e8}.n{text-align:right}
.sum{width:52%;margin:5mm 0 0 auto}.sum td{border:0;padding:1.6mm 2.8mm}.sum tr:last-child td{background:#1f5aa8;color:#fff;font-weight:bold;-webkit-print-color-adjust:exact}
.note{margin-top:8mm;line-height:1.8}.sign{display:flex;justify-content:space-between;margin-top:20mm}.sign div{width:42%;border-top:.3mm solid #555;text-align:center;padding-top:2mm}.new{break-before:page}.f{margin:7mm 0}
C
my %t = (
 th => { co=>'บริษัท ตัวอย่าง ดีไซน์ จำกัด', addr=>'99/9 ถนนตัวอย่าง กรุงเทพฯ 10000 · เลขประจำตัวผู้เสียภาษี 0000000000000', q=>'ใบเสนอราคา', no=>'เลขที่ QT-2569-0158', d=>'วันที่ 12 ธันวาคม 2569',
  c=>'ลูกค้า', cn=>'ร้านกาแฟตัวอย่าง', ca=>'123 ซอยสาธิต กรุงเทพฯ', p=>'โครงการ', pn=>'ออกแบบและตกแต่งร้านสาขาใหม่', pa=>'พื้นที่ 85 ตารางเมตร', h=>['#','รายการ','จำนวน','ราคา/หน่วย','รวม (บาท)'],
  i=>['ออกแบบผังร้านและแบบ 3 มิติ','เคาน์เตอร์บาร์ไม้สักพร้อมท็อปหิน','ชุดโต๊ะเก้าอี้ 4 ที่นั่ง','ระบบไฟส่องสว่างและโคมไฟตกแต่ง','ป้ายหน้าร้านพร้อมไฟ LED','ค่าติดตั้งและขนส่ง'], s=>['รวมเป็นเงิน','ภาษีมูลค่าเพิ่ม 7%','รวมทั้งสิ้น'],
  n=>'หมายเหตุ', nt=>['ราคานี้มีผล 30 วันนับจากวันที่เสนอราคา','ชำระมัดจำ 50% เมื่อยืนยันสั่งงาน ส่วนที่เหลือชำระเมื่อส่งมอบ'], s1=>'ผู้เสนอราคา', s2=>'ผู้อนุมัติ', f=>'แบบยืนยันการสั่งงาน', fl=>['ชื่อผู้ติดต่อ','โทรศัพท์','วันที่ต้องการเริ่มงาน','หมายเหตุ'], lang=>'th' },
 en => { co=>'Sample Design Co., Ltd.', addr=>'99/9 Example Road, Bangkok 10000 · Tax ID 0000000000000', q=>'QUOTATION', no=>'No. QT-2026-0158', d=>'Date 12 December 2026',
  c=>'Customer', cn=>'Example Coffee House', ca=>'123 Demo Lane, Bangkok', p=>'Project', pn=>'Design and fit-out of a new branch', pa=>'Area 85 m²', h=>['#','Description','Qty','Unit price','Amount (THB)'],
  i=>['Floor plan and 3D design','Teak bar counter with stone top','Table set, 4 seats','Lighting and decorative lamps','Shop sign with LED lighting','Installation and delivery'], s=>['Subtotal','VAT 7%','Total'],
  n=>'Notes', nt=>['This price is valid for 30 days from the quotation date.','A 50% deposit is due on order; the rest is due on delivery.'], s1=>'Prepared by', s2=>'Approved by', f=>'Order confirmation form', fl=>['Contact name','Phone','Preferred start date','Notes'], lang=>'en' });
my @q = (1,1,8,1,1,1); my @u = (25000,68000,7500,32500,18000,12000);
for my $l (qw(th en)) { my $x = $t{$l}; my ($rows,$sum) = ('',0);
  for (0..5) { my $a = $q[$_]*$u[$_]; $sum += $a; $rows .= "<tr><td>".($_+1)."</td><td>$x->{i}[$_]</td><td class=n>$q[$_]</td><td class=n>".money($u[$_])."</td><td class=n>".money($a)."</td></tr>\n" }
  my $vat = $sum*.07; my @h = @{$x->{h}}; my $head = join '', map { "<th".($_>1?' class=n':'').">$h[$_]</th>" } 0..4; my @v = ($sum,$vat,$sum+$vat);
  my $tot = join '', map { "<tr><td>$x->{s}[$_]</td><td class=n>".money($v[$_])."</td></tr>" } 0..2;
  my $form = join '', map { "<p class=f>$_ ................................................................................</p>" } @{$x->{fl}};
  put("quotation-$l.html", "<!doctype html><html lang=$l><meta charset=utf-8><title>$x->{q}</title><style>$css</style><div class=top><div><h1>$x->{co}</h1><div class=s>$x->{addr}</div></div><div class=r><h1>$x->{q}</h1><div class=s>$x->{no}<br>$x->{d}</div></div></div><div class=boxes><div class=box><b>$x->{c}</b><br>$x->{cn}<br>$x->{ca}</div><div class=box><b>$x->{p}</b><br>$x->{pn}<br>$x->{pa}</div></div><table><tr>$head</tr>$rows</table><table class=sum>$tot</table><div class=note><b>$x->{n}</b><br>$x->{nt}[0]<br>$x->{nt}[1]</div><div class=sign><div>$x->{s1}</div><div>$x->{s2}</div></div><div class=new><h2>$x->{f}</h2>$form<div class=sign><div>$x->{s1}</div><div>$x->{s2}</div></div></div></html>");
  my @ch = $l eq 'th' ? (['บทที่ 1 บทนำ',3],['บทที่ 2 ขอบเขตงาน',1],['บทที่ 3 การส่งมอบ',1]) : (['Chapter 1 Introduction',3],['Chapter 2 Scope of work',1],['Chapter 3 Delivery',1]);
  my $body = ''; my $first = 1; for my $c (@ch) { for my $k (1..$c->[1]) { $body .= '<div'.($first?'':' class=new').'>'.($k==1?"<h1>$c->[0]</h1>":'')."<p class=note>".(scalar($l eq 'th'?'ข้อความตัวอย่างสำหรับเอกสารทดลอง ไม่ใช่สัญญาจริง ':'Sample text for a demonstration document, not a real contract. ') x 12)."</p></div>"; $first = 0 } }
  put("chapters-$l.html", "<!doctype html><html lang=$l><meta charset=utf-8><title>chapters</title><style>$css</style>$body</html>");
}
# House plan, 12 x 9 m in millimetres, as DXF R2000 text.
my @e; my $h = 0x100; sub ent { my ($type,$layer,@g) = @_; push @e, 0,$type,5,sprintf('%X',$h++),100,'AcDbEntity',8,$layer,@g }
sub line { my ($l,$x,$y,$X,$Y) = @_; ent('LINE',$l,100,'AcDbLine',10,$x,20,$y,11,$X,21,$Y) }
sub poly { my ($l,$closed,@p) = @_; ent('LWPOLYLINE',$l,100,'AcDbPolyline',90,@p/2,70,$closed,map { $_%2 ? (20,$p[$_]) : (10,$p[$_]) } 0..$#p) }
sub esc { join '', map { ord($_) > 126 ? sprintf('\\U+%04X',ord) : $_ } split //, shift }
sub text { my ($l,$x,$y,$s,$v) = @_; ent('TEXT',$l,100,'AcDbText',10,$x,20,$y,40,$s,1,esc($v),7,'THAI',72,1,11,$x,21,$y,100,'AcDbText') }
sub circ { my ($l,$x,$y,$r) = @_; ent('CIRCLE',$l,100,'AcDbCircle',10,$x,20,$y,40,$r) }
sub arc { my ($l,$x,$y,$r,$a,$b) = @_; ent('ARC',$l,100,'AcDbCircle',10,$x,20,$y,40,$r,100,'AcDbArc',50,$a,51,$b) }
my ($W,$H) = (12000,9000); my @gx = (0,4000,8000,12000); my @gy = (0,4500,9000);
for my $i (0..3) { line('GRID',$gx[$i],-2600,$gx[$i],$H+1500); circ('GRID',$gx[$i],$H+1900,400); text('GRID',$gx[$i],$H+1750,350,$i+1) }
for my $i (0..2) { line('GRID',-2600,$gy[$i],$W+800,$gy[$i]); circ('GRID',-3000,$gy[$i],400); text('GRID',-3000,$gy[$i]-150,350,('A'..'C')[$i]) }
poly('WALL',1,-100,-100,$W+100,-100,$W+100,$H+100,-100,$H+100);
for ([100,100,3900,4400],[4100,100,7900,4400],[8100,100,$W-100,4400],[100,4600,3900,$H-100],[4100,4600,7900,$H-100],[8100,4600,$W-100,$H-100]) { my ($a,$b,$c,$d) = @$_; poly('WALL',1,$a,$b,$c,$b,$c,$d,$a,$d) }
for ([1000,0],[5000,0],[1000,$H],[9000,$H]) { my ($x,$y) = @$_; for my $o (-100,0,100) { line('WINDOW',$x,$y+$o,$x+1800,$y+$o) } }
for ([3000,4500],[5200,4500],[10600,4500]) { my ($x,$y) = @$_; arc('DOOR',$x,$y,800,90,180); line('DOOR',$x,$y,$x,$y+800) }
for my $k (0..9) { line('STAIR',4300+$k*250,5200,4300+$k*250,6400) } poly('STAIR',1,4300,5200,6550,5200,6550,6400,4300,6400);
poly('FURNITURE',1,900,6700,2900,6700,2900,8700,900,8700); line('FURNITURE',900,8100,2900,8100); poly('FURNITURE',1,9000,6700,11000,6700,11000,8700,9000,8700); line('FURNITURE',9000,8100,11000,8100);
poly('FURNITURE',1,500,700,1300,700,1300,3300,500,3300); poly('FURNITURE',1,1900,1500,2900,1500,2900,2500,1900,2500); poly('FURNITURE',1,5200,700,6800,700,6800,1600,5200,1600);
poly('FURNITURE',1,8600,600,10600,600,10600,3900,8600,3900); circ('FURNITURE',9000,1200,250); circ('FURNITURE',9000,3300,250);
my @rooms = ([2000,3700,'ห้องนั่งเล่น','LIVING'],[6000,2700,'ครัว','KITCHEN'],[11300,2100,'ที่จอดรถ','CARPORT'],[2000,5500,'ห้องนอน 1','BEDROOM 1'],[6000,7600,'โถงบันได','STAIR HALL'],[10000,5500,'ห้องนอน 2','BEDROOM 2']);
for (@rooms) { my ($x,$y,$a,$b) = @$_; text('TEXT',$x,$y,260,$a) ; text('TEXT',$x,$y-340,180,$b) }
for my $i (0..2) { line('DIM',$gx[$i],-1400,$gx[$i+1],-1400); text('DIM',($gx[$i]+$gx[$i+1])/2,-1300,220,$gx[$i+1]-$gx[$i]) }
for my $x (@gx) { line('DIM',$x-120,-1520,$x+120,-1280) } line('DIM',0,-2100,$W,-2100); text('DIM',$W/2,-2000,220,$W);
my @lay = (['0',7],['GRID',1],['WALL',8],['WINDOW',4],['DOOR',4],['STAIR',30],['FURNITURE',9],['TEXT',7],['DIM',3]); my @g;
push @g, 0,'SECTION',2,'HEADER',9,'$ACADVER',1,'AC1015',9,'$INSUNITS',70,4,9,'$DWGCODEPAGE',3,'ANSI_874',9,'$EXTMIN',10,-3500,20,-2700,9,'$EXTMAX',10,13000,20,11400,0,'ENDSEC',0,'SECTION',2,'TABLES';
push @g, 0,'TABLE',2,'LTYPE',5,'5',100,'AcDbSymbolTable',70,1,0,'LTYPE',5,'14',100,'AcDbSymbolTableRecord',100,'AcDbLinetypeTableRecord',2,'CONTINUOUS',70,0,3,'Solid line',72,65,73,0,40,0,0,'ENDTAB';
push @g, 0,'TABLE',2,'LAYER',5,'2',100,'AcDbSymbolTable',70,scalar @lay; my $lh = 0x20; push @g, map { (0,'LAYER',5,sprintf('%X',$lh++),100,'AcDbSymbolTableRecord',100,'AcDbLayerTableRecord',2,$_->[0],70,0,62,$_->[1],6,'CONTINUOUS') } @lay; push @g, 0,'ENDTAB';
push @g, 0,'TABLE',2,'STYLE',5,'3',100,'AcDbSymbolTable',70,1,0,'STYLE',5,'40',100,'AcDbSymbolTableRecord',100,'AcDbTextStyleTableRecord',2,'THAI',70,0,40,0,41,1,50,0,71,0,42,200,3,'tahoma.ttf',4,'',0,'ENDTAB',0,'ENDSEC';
push @g, 0,'SECTION',2,'ENTITIES',@e,0,'ENDSEC',0,'EOF';
my $dxf = ''; for (my $i = 0; $i < @g; $i += 2) { $dxf .= "$g[$i]\n$g[$i+1]\n" } put('house-plan.dxf',$dxf);
