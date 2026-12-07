Add-Type -Namespace U -Name M -MemberDefinition @"
[DllImport("user32.dll", CharSet=CharSet.Unicode)] public static extern IntPtr SendMessage(IntPtr h, int msg, IntPtr w, string l);
[DllImport("user32.dll")] public static extern bool PostMessage(IntPtr h, int msg, IntPtr w, IntPtr l);
[DllImport("user32.dll")] public static extern IntPtr GetDlgItem(IntPtr h, int id);
[DllImport("user32.dll", CharSet=CharSet.Unicode)] public static extern IntPtr FindWindowEx(IntPtr p, IntPtr after, string cls, string title);
[DllImport("user32.dll")] public static extern bool IsWindowVisible(IntPtr h);
"@ -ErrorAction SilentlyContinue
function Find-EditDeep([IntPtr]$p) {
  $c = [IntPtr]::Zero
  while (($c = [U.M]::FindWindowEx($p, $c, [NullString]::Value, [NullString]::Value)) -ne [IntPtr]::Zero) {
    $sb = New-Object System.Text.StringBuilder 64
    if ([U.M]::IsWindowVisible($c)) {
      $cls = (Get-ClassName $c)
      if ($cls -eq 'Edit') { return $c }
      $r = Find-EditDeep $c; if ($r -ne [IntPtr]::Zero) { return $r }
    }
  }
  return [IntPtr]::Zero
}
Add-Type -Namespace U -Name C -MemberDefinition '[DllImport("user32.dll", CharSet=CharSet.Unicode)] public static extern int GetClassName(IntPtr h, System.Text.StringBuilder s, int n);' -ErrorAction SilentlyContinue
function Get-ClassName([IntPtr]$h) { $s = New-Object System.Text.StringBuilder 128; [void][U.C]::GetClassName($h, $s, 128); $s.ToString() }
function Fill-FileDialog([string]$text) {
  $w = Get-Win
  $d = $w.FindFirst([System.Windows.Automation.TreeScope]::Descendants, (New-Object System.Windows.Automation.PropertyCondition([System.Windows.Automation.AutomationElement]::ClassNameProperty, "#32770")))
  if (-not $d) { return "no dialog" }
  $dh = [IntPtr]$d.Current.NativeWindowHandle
  $cbx = [U.M]::GetDlgItem($dh, 1148)  # file name ComboBoxEx in the Open dialog
  $e = if ($cbx -ne [IntPtr]::Zero) { Find-EditDeep $cbx } else { Find-EditDeep $dh }
  [void][U.M]::SendMessage($e, 0x000C, [IntPtr]::Zero, $text)
  $ok = [U.M]::GetDlgItem($dh, 1); [void][U.M]::PostMessage($ok, 0x00F5, [IntPtr]::Zero, [IntPtr]::Zero)
  return "filled " + $d.Current.Name
}

